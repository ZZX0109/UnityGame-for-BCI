using System.Linq;
using System.Numerics;
using NUnit.Framework;

namespace Neuralife.Rehab.Tests
{
    public class ResearchContracts
    {
        [Test] public void OnlyWristLossLatchesAStop()
        {
            var bind=Enumerable.Repeat(new Pose(Vector3.UnitZ*.02f,Quaternion.Identity),26).ToArray();
            var arm=new HandRetarget(1,0,bind,bind);
            arm.Push(0,1,bind,HandRetarget.All^2);
            Assert.IsNull(arm.Stopped);
            Assert.AreEqual(HandRetarget.All^2,arm.Available);
            arm.Push(10,1,bind,HandRetarget.All);
            Assert.IsFalse(arm.CanScore);
            arm.Push(20,1,bind,HandRetarget.All);
            Assert.IsTrue(arm.CanScore);
            arm.Push(30,1,bind,HandRetarget.All^1);
            arm.Push(40,1,bind,HandRetarget.All);
            Assert.AreEqual("wrist_lost",arm.Stopped);
            Assert.IsFalse(arm.CanScore);
        }

        [Test] public void NoOnsetFromOcclusionOrLongPause()
        {
            foreach(bool gap in new[]{false,true})
            {
                var face=new Face();
                face.Feed(0,0,0,0,0,0);
                if(!gap)face.Feed(10,0,null,0,0,0);
                face.Feed(gap?200:20,0,.8,.8,0,0);
                Assert.IsNull(face.Metrics["onsetGapMs"]);
            }
        }

        [Test] public void DirectCurrentAndDroppedPacketsCannotActivateGrip()
        {
            var window=new ActivationWindow(0,.00001);
            for(int i=0;i<100;i++)window.Feed(i,999.99);
            Assert.AreEqual(0d,window.Value);
            var hand=new TerminalHand();
            window.Feed(102,1);
            window.Apply(hand,110);
            Assert.IsTrue(hand.Locked);
            Assert.IsFalse(hand.Contact);
        }

        [Test] public void ClosedDoorInvalidatesRememberedRoute()
        {
            var plan=new RoomPlan(23);
            var path=plan.Route(0,29);
            Assert.IsNotNull(plan.Cost(path));
            plan.Close(23,29);
            Assert.IsNull(plan.Cost(path));
            Assert.IsNotNull(plan.Cost(plan.Route(23,29)));
        }
    }
}
