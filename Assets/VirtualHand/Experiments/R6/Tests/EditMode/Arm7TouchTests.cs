using System;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;
using NUnit.Framework;

namespace Neuralife.Integration
{
    public class Arm7TouchTests
    {
        [Test]
        public void ContactDisplayCannotWriteBackOrRetainAnOldStep()
        {
            var view=new Arm7Touch();
            var a=new FingerContactEvent{Hand=FingerContactHand.Left,Finger=FingerContactFinger.Thumb,
                Type=FingerContactEventType.Down,ObjectId=9,Point=Vector3.one,Sequence=41};
            var b=a;b.Hand=FingerContactHand.Right;b.Type=FingerContactEventType.Held;
            var off=a;off.Type=FingerContactEventType.Cancel;
            var bad=b;bad.Finger=FingerContactFinger.Index;bad.Point=new Vector3(float.NaN,1,1);
            var next=b;next.ObjectId=82;next.Sequence=42;next.TruthSource=FingerContactTruthSource.InferredContact;
            var up=b;up.Type=FingerContactEventType.Up;
            var events=new[]{a,b,bad,off,next,up};
            view.Read(events);
            Assert.AreEqual(1,view.Count);Assert.IsFalse(view.TryRead(0,out _));
            Assert.IsTrue(view.TryRead(5,out var e));Assert.AreEqual(42ul,e.Sequence);
            Assert.AreEqual(FingerContactTruthSource.InferredContact,e.TruthSource);
            e.Point=Vector3.zero;Assert.AreEqual(Vector3.one,events[4].Point);
            view.Read(Array.Empty<FingerContactEvent>());
            Assert.AreEqual(0,view.Count);Assert.IsFalse(view.TryRead(5,out _));
            view.Read(new[]{a,b});Assert.AreEqual(2,view.Count);
            view.Reset();Assert.IsFalse(view.TryRead(0,out _));Assert.IsFalse(view.TryRead(5,out _));
        }
    }
}
