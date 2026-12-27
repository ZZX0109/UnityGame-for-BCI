using System.IO;
using Neuralife.VirtualHand.TrackedTasks;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Same measured tip locations, clocks and widths on both policies. No physical
    // integration in these EditMode checks. TrackedDeskTests covers gravity separately.
    public class CupGuardTests
    {
        GameObject table;
        TrackedDesk desk;
        TrackedDesk.Contact contact;
        StringWriter log;
        int hand,step;
        readonly float[] pads={.008f,.008f,.008f,.008f,.008f};
        readonly Vector3[] tips={Vector3.zero,Vector3.zero,Vector3.one,Vector3.one,Vector3.one};

        void Acquire(int h,bool guarded)
        {
            hand=h;
            step=0;
            table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            table.transform.localScale=new Vector3(.9f,.05f,.52f);
            log=new StringWriter();
            desk=new TrackedDesk(table.GetComponent<BoxCollider>(),log,guardedPour:guarded);
            contact=desk.Objects[h];
            Tick(20);
            Tick(-.2f);
            Assert.False(contact.item.Held);
            Tick(-.2f);
            Assert.True(contact.item.Held);
            Assert.AreEqual(3,contact.item.SupportMask);
        }

        [TearDown]
        public void Clean()
        {
            desk?.Dispose();
            log?.Dispose();
            Object.DestroyImmediate(table);
        }

        void Tick(float mm,bool valid=true,double gapAt=-1)
        {
            var p=contact.item;
            float radius=p.Size.x*.5f+.008f+mm*.001f;
            tips[0]=p.Position+Vector3.right*radius;
            tips[1]=p.Position-Vector3.right*radius;
            double time=(++step)*.02;
            desk.Sample(hand,valid,tips,pads,new Pose(p.Position,Quaternion.identity),time,null,gapAt);
            desk.Step(step,true,time,time);
        }

        [TestCase(0,false)] [TestCase(0,true)] [TestCase(1,false)] [TestCase(1,true)]
        public void DualGapWaitsOnlyForPreviousOwnerAndNeverScores(int h,bool guarded)
        {
            Acquire(h,guarded);
            Tick(2.8f);
            Assert.AreEqual(guarded,contact.item.Held);
            Assert.Zero(contact.item.SupportMask);
            Assert.Zero(contact.PairBits(h));
            if(!guarded) return;
            Assert.True(desk.ScorePaused);
            Assert.AreEqual("dual_gap",contact.RecoveryKind);
            Tick(-.2f);
            Assert.True(contact.item.Held);
            Assert.AreEqual(3,contact.item.SupportMask);
            Assert.IsNull(contact.RecoveryKind);
            Tick(2.8f);
            Tick(20);
            Assert.False(contact.item.Held);
            Assert.AreEqual("opened",contact.ReleaseReason);
        }

        [TestCase(false)] [TestCase(true)]
        public void MissingUpdateIsDifferentFromTrackingLoss(bool guarded)
        {
            Acquire(0,guarded);
            Tick(0,false,.06);
            Assert.AreEqual(guarded,contact.item.Held);
            if(!guarded) return;
            Assert.True(desk.ScorePaused);
            Assert.AreEqual("missing_update",contact.RecoveryKind);
            Assert.Zero(contact.item.SupportMask);
            Tick(-.2f);
            Assert.True(contact.item.Held);
            Tick(0,false);
            Assert.False(contact.item.Held);
            Assert.AreEqual("tracking_lost",contact.ReleaseReason);
            Tick(-.2f);
            Tick(-.2f);
            Assert.False(contact.item.Held);
        }

        [TestCase(false)] [TestCase(true)]
        public void RetainedFrameExpiresBeforeLateFreshOrNoCallback(bool fresh)
        {
            Acquire(1,true);
            Tick(0,false,.06);
            Tick(0,false,.06);
            Assert.True(contact.item.Held);
            if(fresh) Tick(-.2f);
            else desk.Step(6,false,.12,.1);
            Assert.False(contact.item.Held);
            Assert.AreEqual("tracking_lost",contact.ReleaseReason);
        }

        [TestCase(false)] [TestCase(true)]
        public void ReadoutDoesNotConsumeRelease(bool active)
        {
            Acquire(0,true);
            desk.ReadoutActive=active;
            Tick(-.2f);
            if(active)
                StringAssert.Contains("owner L",GripReadout.Summary(contact,.08));
            Tick(2.8f);
            Assert.True(contact.item.Held);
            Assert.True(desk.ScorePaused);
            if(active) Assert.Greater(contact.WeakMilliseconds(.11),0);
            Tick(20);
            Assert.False(contact.item.Held);
            Assert.AreEqual("opened",contact.LastRelease);
            Assert.AreEqual(step,contact.LastReleaseStep);
            if(active)
            {
                string first=GripReadout.Summary(contact,.12);
                StringAssert.Contains("opened",first);
                Assert.AreEqual(first,GripReadout.Summary(contact,.12));
            }
            desk.Step(step+1,false,.13,.12);
            string output=log.ToString();
            Assert.True(output.IndexOf("opened")>=0);
            Assert.AreEqual(output.IndexOf("opened"),output.LastIndexOf("opened"));
        }

        [Test]
        public void CallbackStallCancelsStrongHoldAndNeverScores()
        {
            Acquire(0,true);
            desk.Step(4,false,.100,.06);
            Assert.True(contact.item.Held);
            desk.Step(5,false,.106,.06);
            Assert.True(desk.ScorePaused);
            Assert.False(contact.item.Held);
            Assert.AreEqual("tracking_lost",contact.ReleaseReason);
            desk.Step(6,false,.12,.06);
            string output=log.ToString();
            int first=output.IndexOf("tracking_lost");
            Assert.True(first>=0 && first==output.LastIndexOf("tracking_lost"));
        }

        [Test]
        public void WeakTimeoutSurvivesStallAndNewData()
        {
            Acquire(0,true);
            Tick(2.8f);
            step+=3;
            Tick(-.2f);
            Assert.False(contact.item.Held);
            Assert.AreEqual("support_timeout",contact.ReleaseReason);
        }

        [TestCase(0)] [TestCase(1)]
        public void CompressedStartIsNotALicenseToCrossTheCore(int h)
        {
            Acquire(h,true);
            var p=contact.item;
            var a=Vector3.right*(p.Size.x*.5f-.002f);
            var b=Vector3.left*(p.Size.x*.5f+.008f);
            Assert.True(contact.CrossedSolid(a,b));
            Assert.False(contact.CrossedSolid(a+Vector3.up*.1f,b+Vector3.up*.1f));
            desk.Select(1);
            Assert.False(desk.GuardedPour);
            foreach(var c in desk.Objects) Assert.False(c.Guarded);
        }
    }
}
