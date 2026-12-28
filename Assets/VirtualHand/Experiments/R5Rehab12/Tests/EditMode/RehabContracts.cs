using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.Rehab.Tests
{
    public class RehabContracts
    {
        [Test]
        public void InvalidNeighbourCannotAuthoriseASweep()
        {
            var arm=new SharedArm();
            arm.Step("a",100);arm.Step("confirm",200);
            arm.B.X=float.NaN;
            var pose=arm.Q;
            arm.Step("next",300);
            Assert.True(arm.Locked);
            Assert.AreEqual(pose,arm.Q);
            Assert.Zero(arm.Sweep.Count);
        }

        [TestCase(float.NaN)]
        [TestCase(-.1f)]
        public void InvalidStabilitySpeedCannotFinish(float speed)
        {
            var arm=new SharedArm{StabilitySpeed=speed};
            foreach(var key in Catalog.Keys(arm.Demo))arm.Step(key,arm.Time+100);
            Assert.False(arm.Done);
            Assert.True(arm.Locked);
        }

        [Test]
        public void RepeatableVirtualArmSweeps()
        {
            int checks=0,samples=0,completed=0;
            long hash=17;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            for(int i=0;i<256;i++)
            {
                var arm=new SharedArm();
                foreach(var key in Catalog.Keys(arm.Demo))arm.Step(key,arm.Time+100);
                checks+=arm.Checks;
                samples+=arm.Sweep.Count;
                if(arm.Done)completed++;
                foreach(var p in arm.Sweep)
                    hash=unchecked((hash*31+p.X.GetHashCode())*31+p.Y.GetHashCode());
            }
            Debug.Log($"SharedArm checks={checks} samples={samples} hash={hash} ms={timer.Elapsed.TotalMilliseconds:F3}");
            Assert.AreEqual(256,completed);
        }

        [Test] public void EveryTrialHasReachableOutcomeAndCounterexample()
        {
            Assert.AreEqual(12,Catalog.All.Count);
            foreach(var make in Catalog.All.Values)
            foreach(bool example in new[]{true,false})
            {
                var lab=make();
                foreach(var key in Catalog.Keys(example?lab.Demo:lab.Fault))
                {
                    lab.Step(key,lab.Time+100);
                    var canvas=new Canvas();lab.Draw(canvas);
                    Assert.IsNotEmpty(canvas.Items,lab.Id);
                }
                Assert.AreEqual(example,lab.Done,lab.Id);
                if(!example)Assert.IsTrue(lab.Locked || lab.Reason!=null);
            }
        }
        [Test] public void FaceHasFiveAddressableChannels()
        {
            var prefab=Resources.Load<GameObject>("M10Face");
            Assert.IsNotNull(prefab);
            var mesh=prefab.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh;
            Assert.That(Face.Channels.All(k=>mesh.GetBlendShapeIndex(k)>=0));
            Assert.IsNotNull(Resources.Load<Font>("Fonts/RehabUiSC"));
        }
    }
}
