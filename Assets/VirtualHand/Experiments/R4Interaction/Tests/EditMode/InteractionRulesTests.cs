using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.R4Interaction.Tests
{
    public class InteractionRulesTests
    {
        [TestCase(2,17)] [TestCase(6,17)] [TestCase(12,17)]
        [TestCase(2,81)] [TestCase(6,81)] [TestCase(12,81)]
        public void EqualCupsAreRefusedInEitherOrder(int count,int seed)
        {
            var items=Item.Layout(count,seed);
            Assert.AreEqual(items[0].Name,items[1].Name);
            var gate=new Arbiter();
            var all=items.Select(x=>new Evidence{Id=x.Id,Mask=x.Wrap?31:0,Fresh=true}).ToArray();
            for(int i=1;i<=4;i++) Assert.Zero(gate.Choose(i,i%2==1?all:all.Reverse().ToArray(),0));
            Assert.AreEqual("ambiguous",gate.Reason);
        }

        [Test]
        public void CupHasOneBodyIncludingHandle()
        {
            var root=new GameObject();
            try
            {
                var cup=DeskProp.Make(Item.Layout(2,17)[0],root.transform,Vector3.zero,null);
                Assert.AreEqual(1,root.GetComponentsInChildren<Rigidbody>().Length);
                Assert.AreEqual(28,cup.Profile.colliders.Length);
                Assert.True(cup.Profile.colliders.All(c=>c.attachedRigidbody==cup.Body));
                Assert.True(cup.Profile.TryValidate(out _,out _));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(false)] [TestCase(true)]
        public void PadsMatchPhysicalOpening(bool fine)
        {
            var root=new GameObject();
            try
            {
                var spec=new ToolSpec(fine);
                var jaws=root.AddComponent<JawContacts>();
                jaws.Build(spec);
                foreach(var gap in new[]{spec.Min,spec.Max})
                {
                    jaws.SetGap(gap);
                    Physics.SyncTransforms();
                    var pads=root.GetComponentsInChildren<BoxCollider>()
                        .Where(x=>Mathf.Abs(x.transform.localPosition.x+spec.Reach)<.0001f)
                        .OrderBy(x=>x.bounds.center.z).ToArray();
                    Assert.AreEqual(2,pads.Length);
                    Assert.That(pads[1].bounds.min.z-pads[0].bounds.max.z,Is.EqualTo(gap).Within(.00001f));
                    Assert.True(pads.All(c=>c.GetComponent<Renderer>()));
                }
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void NoFeedbackAfterStop()
        {
            var o=new HintObserver(new Trace("edit",81,"test","Fake",.02),FeedbackMode.Fake,.02);
            var s=new PatchSample{Side=2,Id=8,Gap=.0002f};
            o.Observe(1,s);
            o.Stop();
            for(int i=2;i<=6;i++) o.Observe(i,s);
            Assert.IsEmpty(o.Fake.Received);
        }
    }
}
