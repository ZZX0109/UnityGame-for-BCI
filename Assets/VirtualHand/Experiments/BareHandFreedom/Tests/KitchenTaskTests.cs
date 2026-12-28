using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    public sealed class KitchenTaskTests
    {
        [Test]
        public void MilkNeedsRayThroughOpeningWithCupUprightAndMouthAboveIt()
        {
            var top = new Vector3(.2f,.1f,-.3f);
            var start = top + Vector3.up*.15f;
            Assert.IsTrue(PourTask.Receiver(start,top,Vector3.up,out var height,out var miss));
            Assert.AreEqual(.15f,height,1e-5f);
            Assert.AreEqual(0,miss,1e-5f);
            Assert.IsFalse(PourTask.Receiver(start + Vector3.right*.033f,top,Vector3.up,out _,out _));
            Assert.IsFalse(PourTask.Receiver(start,top,Vector3.right,out _,out _));
            Assert.IsFalse(PourTask.Receiver(top - Vector3.up*.01f,top,Vector3.up,out _,out _));
            var up = Quaternion.Euler(0,0,15)*Vector3.up;
            Assert.IsTrue(PourTask.Receiver(start+Vector3.right*.01f,top,up,out height,out miss));
            Assert.AreEqual(.01f/Mathf.Cos(15*Mathf.Deg2Rad),miss,1e-5f);
        }

        [Test]
        public void MilkConservesVolumeAndOnlyCreditsDualGripDelivery()
        {
            var pour = new PourTask();
            Assert.AreEqual(0,pour.Transfer(20,.2f,true,true,0));
            pour.Transfer(120,.2f,false,true,0);
            Assert.AreEqual(19,pour.Spilled,.001f);
            pour.Transfer(120,.2f,true,false,0);
            Assert.AreEqual(19,pour.Filled,.001f);
            Assert.AreEqual(0,pour.Controlled);
            pour.Transfer(120,1.5f,true,true,0);
            Assert.Greater(pour.Controlled,PourTask.Goal);
            pour.Transfer(120,2,true,true,0);
            Assert.AreEqual(PourTask.Capacity,pour.Filled,.001f);
            Assert.AreEqual(100,pour.Spilled,.001f);
            Assert.AreEqual(0,pour.Remaining,.001f);
            pour.Transfer(0,2,false,true,90);
            Assert.AreEqual(0,pour.Filled,.001f);
            Assert.AreEqual(0,pour.Controlled,.001f);
            Assert.AreEqual(PourTask.Initial,pour.Spilled,.001f);
        }

        [Test]
        public void ContinuousFlowIndependentOfFixedStepAndStopsOnReturn()
        {
            var a = new PourTask();
            var b = new PourTask();
            for (int i=0;i<50;i++) a.Transfer(105,.02f,true,true,0);
            for (int i=0;i<100;i++) b.Transfer(105,.01f,true,true,0);
            Assert.AreEqual(a.Controlled,b.Controlled,.001f);
            a.Transfer(0,.5f,true,true,0);
            Assert.AreEqual(a.Controlled,b.Controlled,.001f);
        }

        [Test]
        public void GuidedStrokeNeedsDescentAcrossWholeSectionAndRearming()
        {
            var s = new SliceTask.Stroke();
            bool At(float y) => s.Step(Vector3.up*y,true,false);
            Assert.IsFalse(At(-.028f));
            Assert.IsFalse(At(.034f));
            Assert.IsFalse(At(-.031f), "A discontinuous jump cannot cut");
            Assert.IsFalse(At(.040f));
            Assert.IsFalse(At(.025f));
            Assert.IsFalse(At(.006f));
            Assert.IsFalse(At(-.014f));
            Assert.IsTrue(At(-.028f));
            Assert.IsFalse(At(-.03f), "Only one separation per stroke");
        }

        [TestCase(.007f,0,true,false)]
        [TestCase(0,.02f,true,false)]
        [TestCase(0,0,false,false)]
        [TestCase(0,0,true,true)]
        public void MisalignmentLossOrFingertipContactCancelsProgress(float x,float z,bool stable,bool guarded)
        {
            var s = new SliceTask.Stroke();
            s.Step(Vector3.up*.04f,true,false);
            s.Step(Vector3.up*.02f,true,false);
            s.Step(new Vector3(x,0,z),stable,guarded);
            Assert.IsFalse(s.Active);
            Assert.IsFalse(s.Step(Vector3.down*.015f,true,false));
            Assert.IsFalse(s.Step(Vector3.down*.029f,true,false));
        }

        [TestCase(-.087f,-.017f)]
        [TestCase(-.007f,.033f)]
        [TestCase(.043f,.087f)]
        public void GeneratedPotatoSectionIsClosedAndOutwardOriented(float a,float b)
        {
            var mesh = SliceTask.Section(a,b);
            try
            {
                Assert.AreEqual(a,mesh.bounds.min.x,1e-6f);
                Assert.AreEqual(b,mesh.bounds.max.x,1e-6f);
                var edges = new HashSet<(int,int)>();
                var t = mesh.triangles;
                var v = mesh.vertices;
                float volume = 0;
                for (int i=0; i<t.Length; i+=3)
                {
                    for (int j=0; j<3; j++)
                        Assert.True(edges.Add((t[i+j],t[i+(j+1)%3])));
                    volume += Vector3.Dot(v[t[i]],Vector3.Cross(v[t[i+1]],v[t[i+2]]))/6f;
                }
                foreach (var e in edges) Assert.True(edges.Contains((e.Item2,e.Item1)));
                Assert.Greater(volume,0);
            }
            finally { Object.DestroyImmediate(mesh); }
        }
    }
}
