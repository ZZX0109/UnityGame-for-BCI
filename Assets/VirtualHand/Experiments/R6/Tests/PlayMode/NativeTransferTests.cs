using NUnit.Framework;
using UnityEngine;

namespace Neuralife.R6.Tests
{
    // Must run in PlayMode with real Unity physics and default gravity.
    public sealed class NativeTransferTests
    {
        [TestCase(60)]
        [TestCase(90)]
        [TestCase(120)]
        public void LocalWorldMustActuallyTransportAndRelease(int fps){
            var before=Physics.gravity;
            using(var rig=new NativeTransfer()){
                Assert.That(rig.Isolated,Is.True);
                for(int i=0;i<2*fps&&!rig.Trial.Done;i++)rig.Pump(1.0/fps);
                var t=rig.Trial;
                Assert.AreEqual(264,rig.Calls);
                Assert.IsTrue(t.Passed,"Native transfer failed "+t.Pilot.Reason+
                    " stable="+t.Stable+" moved="+t.Moved+" slip="+t.Slip+" release="+t.Pilot.Release);
                Assert.GreaterOrEqual(t.Moved,.025);
                Assert.LessOrEqual(t.PadSlip,.008);
                Assert.GreaterOrEqual(t.Open,8);
                Assert.AreEqual(266,rig.Csv().Split('\n').Length);
                Assert.IsFalse(rig.Step());
                Assert.AreEqual(264,rig.Calls);
            }
            Assert.AreEqual(before,Physics.gravity);
        }

        [Test] public void SlickHeavyBlockMustNotBeReportedAsHeld(){
            using(var rig=new NativeTransfer(.24f,.04f)){
                for(int i=0;i<264;i++)Assert.IsTrue(rig.Step());
                Assert.IsFalse(rig.Trial.Passed);
                Assert.IsFalse(rig.Trial.Pilot.Transferring);
                Assert.IsNotEmpty(rig.Trial.Pilot.Reason);
            }
        }

        [Test] public void AbortAndBacklogAreLatched(){
            using(var rig=new NativeTransfer()){
                rig.Pump(.1);
                Assert.AreEqual(24,rig.Calls);
                rig.Stop();rig.Pump(.1);
                Assert.IsFalse(rig.Step());
                Assert.AreEqual(24,rig.Calls);
            }
            using(var rig=new NativeTransfer()){
                rig.Pump(.251);
                Assert.AreEqual(0,rig.Calls);
                Assert.AreEqual("backlog",rig.Trial.Pilot.Reason);
            }
        }
    }
}
