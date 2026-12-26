using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.Rehab.Tests
{
    public class RehabContracts
    {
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
