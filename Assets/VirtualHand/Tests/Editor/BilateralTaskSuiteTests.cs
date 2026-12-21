// Rule-level fixtures only. They never represent player input or physical binding.
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class BilateralTaskSuiteTests
    {
        BilateralTaskSuite s;
        [SetUp] public void SetUp()
        {
            s=new BilateralTaskSuite(()=>Vector3.zero,()=>new Vector3(1,.05f,.8f),_=>{}) {SimDeltaTime=.02f};
            s.BuildAll();
        }
        [TearDown] public void TearDown() => s.DestroyAll();
        [TestCase(-.00554f,false)]
        [TestCase(-.00253f,false)]
        [TestCase(float.NaN,false)]
        [TestCase(float.PositiveInfinity,false)]
        [TestCase(.0001f,true)]
        public void InsertionRequiresFreeShaftAcrossWholeHand(float gap,bool allowed)
        {
            Assert.AreEqual(allowed,BilateralTaskSuite.ShaftClear(gap));
        }
        void Tick(int n=1) { for(int i=0;i<n;i++) s.TickTask(); }
        void Pair(BilateralProp a,BilateralProp b)
        {
            a.Held=b.Held=true;
            a.SupportMask=b.SupportMask=3;
            a.Holder=SeatedHandSide.Left;
            b.Holder=SeatedHandSide.Right;
        }
        void Pour(float x,float y,float angle=75)
        {
            s.Jug.Held=true;
            var q=Quaternion.Euler(0,0,angle);
            s.Jug.Root.transform.SetPositionAndRotation(s.Cup.Position+new Vector3(x,y+.05f,0)-q*Vector3.up*.0375f,q);
        }
        [Test] public void SwappedHandsCannotUnlock()
        {
            s.SelectTask(BilateralTaskId.UnscrewLid);
            Pair(s.Lid,s.Jar);
            for(int i=0;i<=48;i++)
            {
                s.Lid.Root.transform.rotation=Quaternion.Euler(0,-30*i,0);
                Tick();
            }
            Assert.Zero(s.LidTurnProgress);
        }

        [Test] public void WrongWayAndSingleFingerCannotUnlock()
        {
            s.SelectTask(BilateralTaskId.UnscrewLid);
            Pair(s.Jar,s.Lid);
            Tick();
            s.Lid.Root.transform.rotation=Quaternion.AngleAxis(20,Vector3.up); Tick();
            Assert.Zero(s.LidTurnProgress);
            s.Lid.SupportMask=1;
            s.Lid.Root.transform.rotation=Quaternion.AngleAxis(-20,Vector3.up); Tick();
            Assert.Zero(s.LidTurnProgress);
        }

        [TestCase(0,-.02f,80)]
        [TestCase(.04f,.1f,80)]
        [TestCase(0,.1f,54)]
        public void RejectPour(float x,float y,float angle)
        {
            s.SelectTask(BilateralTaskId.PourMilk);
            Pour(x,y,angle); Tick(100);
            Assert.Zero(s.MilkInCupL);
        }
        [TestCase(0,0,false)]
        [TestCase(1,0,false)]
        [TestCase(3,42,false)]
        [TestCase(3,0,true)]
        public void BilateralPourRequiresTwoSupportsAndSpillBudget(int mask,int wasted,bool ok)
        {
            s.SelectTask(BilateralTaskId.PourMilk);
            s.Cup.Held=true; s.Cup.Holder=SeatedHandSide.Left; s.Cup.SupportMask=mask;
            s.Jug.Holder=SeatedHandSide.Right; s.Jug.SupportMask=3;
            Pour(.06f,.1f); Tick(wasted);
            Pour(0,.1f); Tick(46);
            Assert.That(s.MilkInCupL,Is.EqualTo(.2024f).Within(.0001f));
            Assert.False(s.PourSuccess,"尚未回正");
            Pour(0,.1f,0); Tick();
            Assert.AreEqual(ok,s.PourSuccess);
        }
        [TestCase(-.0015f,.04f)]
        [TestCase(.04f,-.0001f)]
        [TestCase(float.NaN,.04f)]
        [TestCase(.04f,float.PositiveInfinity)]
        public void OppositeHandMustClearBeforeFlowAndCompletion(float left,float right)
        {
            s.SelectTask(BilateralTaskId.PourMilk);
            s.Cup.Held=true; s.Cup.Holder=SeatedHandSide.Left; s.Cup.SupportMask=3;
            s.Jug.Holder=SeatedHandSide.Right; s.Jug.SupportMask=3;
            Pour(0,.1f);
            s.ObservePourGaps(left,right); Tick(46);
            Assert.Zero(s.MilkInCupL); Assert.Zero(s.ValidPourSeconds);
            s.ObservePourGaps(.01f,.01f); Tick(46);
            Assert.That(s.MilkInCupL,Is.EqualTo(.2024f).Within(.0001f));
            Pour(0,.1f,0); s.ObservePourGaps(left,right); Tick();
            Assert.False(s.PourSuccess);
            s.ObservePourGaps(.01f,.01f); Tick();
            Assert.True(s.PourSuccess);
        }
        [Test] public void StreamFollowsMeteredVolumeAndMouthPlane()
        {
            s.SelectTask(BilateralTaskId.PourMilk);
            Pair(s.Cup,s.Jug);
            Pour(0,.1f); Tick();
            Assert.True(s.MilkStream.HasValue);
            Assert.That(s.StreamToCupM,Is.EqualTo(.1f-.045f*Mathf.Sin(75*Mathf.Deg2Rad)).Within(.0001f));
            var hit=s.MilkStream.Value.GetPoint(s.StreamToCupM.Value);
            Assert.That(hit.y,Is.EqualTo(s.Cup.Position.y+.05f).Within(.0001f));
            Assert.That(hit.x,Is.EqualTo(s.Cup.Position.x-.045f*Mathf.Cos(75*Mathf.Deg2Rad)).Within(.0001f));
            Pour(.06f,.1f); Tick();
            Assert.True(s.MilkStream.HasValue);
            Assert.False(s.StreamToCupM.HasValue);
            s.ObservePourGaps(-.001f,.02f); Tick();
            Assert.False(s.MilkStream.HasValue);
            s.ObservePourGaps(.01f,.02f);
            Pour(0,.1f); Tick(240);
            Assert.False(s.MilkStream.HasValue,"empty jug");
            s.ResetTask();
            Assert.False(s.MilkStream.HasValue);
            Assert.False(s.StreamToCupM.HasValue);
        }
        [Test] public void BriefStopJustBelowFlowAngleIsNotAReturn()
        {
            s.SelectTask(BilateralTaskId.PourMilk);
            s.Cup.Held=true; s.Cup.Holder=SeatedHandSide.Left; s.Cup.SupportMask=3;
            s.Jug.Holder=SeatedHandSide.Right; s.Jug.SupportMask=3;
            Pour(0,.1f); Tick(59);
            Pour(0,.1f,54); Tick();
            Assert.False(s.PourSuccess);
            s.Jug.ClearOwnership(); Tick();
            Assert.True(s.PourInterrupted);
            Assert.False(s.PourSuccess);
        }
        [Test] public void LostCupCannotResumeForCredit()
        {
            s.SelectTask(BilateralTaskId.PourMilk);
            s.Cup.Held=true; s.Cup.Holder=SeatedHandSide.Left; s.Cup.SupportMask=3;
            s.Jug.Holder=SeatedHandSide.Right; s.Jug.SupportMask=3;
            Pour(0,.1f); Tick(20); s.Cup.ClearOwnership(); Tick(1);
            s.Cup.Held=true; s.Cup.Holder=SeatedHandSide.Left; s.Cup.SupportMask=3; Tick(26);
            Assert.True(s.PourInterrupted); Assert.False(s.PourSuccess);
            s.ResetTask(); Assert.False(s.PourInterrupted); Assert.Zero(s.ValidPourSeconds);
        }
        [Test] public void PourPauseResume()
        {
            s.SelectTask(BilateralTaskId.PourMilk);
            s.Practice=true;
            Pour(0,.1f); Tick(20);
            float start=s.MilkInCupL;
            Assert.That(start,Is.EqualTo(.088f).Within(.00001f));
            Pour(.06f,.1f); Tick(20);
            Assert.That(s.PourPausedMidway && start==s.MilkInCupL);
            Pour(0,.1f); Tick(30);
            Assert.True(s.PourSuccess);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RelativeTurnsThenLift(bool whole)
        {
            s.SelectTask(BilateralTaskId.UnscrewLid);
            var thread=s.Jar.Root.GetComponent<HingeJoint>();
            Assert.IsNull(s.Lid.Root.GetComponent<Joint>());
            Assert.AreSame(s.Lid.Body,thread.connectedBody);
            Assert.True(thread.enableCollision && s.Jar.Body.useGravity && s.Lid.Body.useGravity);
            Assert.Less(Vector3.Distance(s.Jar.Root.transform.TransformPoint(thread.anchor),
                s.Lid.Root.transform.TransformPoint(thread.connectedAnchor)),.00001f);
            Pair(s.Jar,s.Lid);
            for(int i=0;i<=72;i++)
            {
                s.Lid.Root.transform.rotation=Quaternion.AngleAxis(-i*15,Vector3.up);
                if(whole) s.Jar.Root.transform.rotation=s.Lid.Rotation;
                Tick();
            }
            Assert.That(s.LidTurnProgress,Is.EqualTo(whole?0:3).Within(.0001f));
            Assert.False(s.LidLiftedOff);
            s.Lid.Root.transform.position+=Vector3.up*.041f;
            Tick();
            Assert.AreEqual(!whole,s.LidLiftedOff);
            Assert.AreEqual(whole,s.Jar.Root.GetComponent<HingeJoint>()!=null);
            s.ResetTask();
            Assert.AreEqual(1,s.Jar.Root.GetComponents<HingeJoint>().Length);
            Assert.Zero(s.LidTurnProgress);
        }

        [Test] public void SideGripRequiresConnectedBottleAndUnlockBeforeLift()
        {
            s.SelectTask(BilateralTaskId.UnscrewLid);
            Assert.AreEqual(612,s.JarGrip.Id);
            var link=s.Jar.Root.GetComponent<FixedJoint>();
            Assert.AreSame(s.JarGrip.Body,link.connectedBody);
            Assert.IsNull(s.JarGrip.Root.GetComponent<Joint>());
            Assert.True(link.enableCollision);
            Pair(s.JarGrip,s.Lid);
            s.Lid.Root.transform.position+=Vector3.up*.05f;
            Tick(); Assert.False(s.LidLiftedOff);
            s.Lid.Root.transform.position=s.Lid.Initial;
            link.connectedBody=null;
            Tick(); s.Lid.Root.transform.rotation=Quaternion.Euler(0,20,0); Tick();
            Assert.Zero(s.LidTurnProgress);
        }

        [TestCase(0,false,false)]
        [TestCase(.002f,true,false)]
        [TestCase(0,true,true)]
        public void CapCrossing(float offset,bool advance,bool expected)
        {
            s.SelectTask(BilateralTaskId.CapPen);
            Pair(s.Cap,s.Pen);
            s.Pen.Root.transform.position=s.Cap.Position+new Vector3(offset,.135f,0);
            Tick(120);
            Assert.Zero(s.CapInsertDepthM);
            if(advance)
                for(int i=0;i<13;i++) { s.Pen.Root.transform.position-=Vector3.up*.005f; Tick(); }
            Assert.AreEqual(expected,s.CapSeated);
            Assert.AreEqual(expected,s.CapRetained);
            s.Pen.Root.transform.position+=Vector3.up*.08f;
            Tick(); Assert.Zero(s.CapInsertDepthM);
            Assert.AreEqual(expected,s.CapSeated,"Insertion history must survive withdrawal");
            Assert.False(s.CapRetained,"Withdrawn tip cannot be retained");
        }

        [TestCase(false,false)]
        [TestCase(true,false)]
        [TestCase(true,true)]
        public void TrayRequiresTransportAndSupport(bool both,bool drop)
        {
            s.SelectTask(BilateralTaskId.CarryTray);
            Assert.Greater(Vector3.Distance(s.Tray.Position,s.TrayTargetCenter),s.TrayTargetRadiusM);
            Assert.True(s.TryGrab(SeatedHandSide.Left,s.Tray.Position,out _));
            Assert.False(s.TryGrab(SeatedHandSide.Right,Vector3.one*2,out _));
            if(both) Assert.True(s.TryGrab(SeatedHandSide.Right,s.Tray.Position,out _));
            Tick(20);
            Assert.False(s.TrayDelivered);
            s.Tray.Root.transform.position+=Vector3.up*.04f;
            s.CupOnTray.Root.transform.position+=Vector3.up*.04f;
            Tick();
            s.Tray.Root.transform.position+=Vector3.forward*.18f;
            s.CupOnTray.Root.transform.position+=Vector3.forward*.18f;
            if(drop) s.CupOnTray.Root.transform.position+=Vector3.up*.05f;
            Tick(20);
            Assert.AreEqual(both&&!drop,s.TrayDelivered);
            s.Release(SeatedHandSide.Right);
            Assert.False(s.TrayCarriedByBothHands);
            s.Tray.Root.transform.rotation=Quaternion.Euler(0,0,30);
            Tick(); Assert.True(s.TrayTiltedSpill);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void VirtualActionNeedsFullCycle(bool controlled)
        {
            s.SelectTask(BilateralTaskId.CutPotato);
            s.Practice=true;
            s.Knife.Held=controlled;
            s.Knife.Root.transform.position=s.Potato.Position;
            Tick(40);
            Assert.Zero(s.SliceThicknessesM.Count);
            for(int k=0;k<3;k++)
            {
                for(int j=6;j>=-2;j--)
                {
                    s.Knife.Root.transform.position=s.Potato.Position+Vector3.up*(.01f*j);
                    Tick();
                }
                Tick(20);
                Assert.AreEqual(controlled?k+1:0,s.SliceThicknessesM.Count);
            }
        }

        [TestCase("none",3)]
        [TestCase("hover",0)]
        [TestCase("lost",0)]
        [TestCase("slip",0)]
        [TestCase("overlap",0)]
        public void SurfaceStrokesNeedUnbrokenSupport(string fault,int count)
        {
            s.SelectTask(BilateralTaskId.CutPotato);
            Pair(s.Potato,s.Knife);
            s.Knife.SupportMask=3;
            s.ObserveToolGap(fault=="overlap"?-.001f:.01f);
            for(int n=0;n<3;n++)
            {
                foreach(float height in new[]{.065f,.055f,.0475f,.048f,.0475f})
                {
                    s.Potato.SupportMask=fault=="hover" || (fault=="lost" && height==.055f)?0:3;
                    s.Potato.Root.transform.position=s.Potato.Initial+Vector3.right*(fault=="slip" && height<.06f?.008f:0);
                    s.Knife.Root.transform.position=s.Potato.Position+Vector3.up*height;
                    Physics.SyncTransforms();
                    Tick();
                }
                Assert.AreEqual(count>0?n+1:0,s.SliceThicknessesM.Count);
            }
        }

        [Test] public void CupAboveDeskAndNotABox()
        {
            s.SelectTask(BilateralTaskId.PourMilk);
            Assert.That(s.Cup.Position.y-.05f,Is.EqualTo(.025f).Within(1e-6));
            Assert.False(s.TryGrab(SeatedHandSide.Right,s.Cup.Position+new Vector3(.051f,0,.051f),out _));
        }

        [TestCase(BilateralTaskId.PourMilk)]
        [TestCase(BilateralTaskId.UnscrewLid)]
        [TestCase(BilateralTaskId.CapPen)]
        [TestCase(BilateralTaskId.CarryTray)]
        [TestCase(BilateralTaskId.CutPotato)]
        public void ResetClearsMotionAndScore(BilateralTaskId id)
        {
            s.SelectTask(id);
            foreach(var prop in s.ActiveProps)
            {
                prop.Held=true;
                prop.Root.transform.rotation=Quaternion.Euler(40,13,2);
                prop.Body.velocity=Vector3.up;
                Assert.AreEqual(Vector3.one,prop.Root.transform.localScale);
            }
            s.MilkInCupL=s.LidTurnProgress=s.CapInsertDepthM=1;
            s.SliceThicknessesM.Add(.012f);
            s.ResetTask();
            Tick(10);
            foreach(var prop in s.ActiveProps)
            {
                Assert.False(prop.Held);
                Assert.AreEqual(prop.InitialRotation,prop.Rotation);
                Assert.AreEqual(Vector3.zero,prop.Body.velocity);
            }
            Assert.Zero(s.SliceThicknessesM.Count+s.MilkInCupL+s.LidTurnProgress+s.CapInsertDepthM);
            Assert.False(s.TrayDelivered||s.PourSuccess||s.CapSeated||s.LidLiftedOff);
        }
    }
}
