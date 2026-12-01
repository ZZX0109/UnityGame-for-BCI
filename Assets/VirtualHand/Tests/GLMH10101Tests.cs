using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H10-101 targeted EditMode tests: fingertip-to-palm translation and
    /// inter-finger pass-off scenario layer over accepted H08 events.
    /// </summary>
    public class GLMH10101Tests
    {
        private static ulong _seq;

        private static FingerContactEvent Ev(FingerContactEventType type, FingerContactHand hand,
            FingerContactFinger finger, int objectId, double t)
        {
            _seq++;
            return new FingerContactEvent
            {
                Type = type, Hand = hand, Finger = finger, ObjectId = objectId,
                Point = Vector3.zero, Normal = Vector3.up, Time = t,
                Sequence = _seq, TruthSource = FingerContactTruthSource.EngineCollision,
                CancelReason = FingerContactCancelReason.None,
            };
        }

        [Test]
        public void Acquire_OnFingertip_ThenSlideToPalm()
        {
            var rt = new GLMH10101Runtime(0.06f);
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0) }, 1.0);
            Assert.AreEqual(TransferPhase.OnFingertip, rt.PhaseOf(FingerContactHand.Left));

            Assert.IsFalse(rt.FeedTranslation(FingerContactHand.Left, 0.03f, 1.1), "not yet at the palm");
            Assert.AreEqual(TransferPhase.SlidingToPalm, rt.PhaseOf(FingerContactHand.Left));
            Assert.AreEqual(0.03f, rt.Travelled(FingerContactHand.Left), 1e-5f);

            Assert.IsTrue(rt.FeedTranslation(FingerContactHand.Left, 0.03f, 1.2), "palm arrival reported once");
            Assert.AreEqual(TransferPhase.InPalm, rt.PhaseOf(FingerContactHand.Left));
            Assert.AreEqual(0.06f, rt.Travelled(FingerContactHand.Left), 1e-5f);

            // Palm arrival is logged exactly once: acquire + sliding + palm.
            Assert.AreEqual(3, rt.Log.Count, "acquire, sliding, palm arrival = 3 lines");
        }

        [Test]
        public void PassOff_BetweenFingers_ResetsTravel()
        {
            var rt = new GLMH10101Runtime(0.06f);
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 2, 1.0) }, 1.0);
            rt.FeedTranslation(FingerContactHand.Right, 0.05f, 1.1);

            // Middle finger takes the object.
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Middle, 2, 1.5) }, 1.5);
            Assert.AreEqual(TransferPhase.PassedToOtherFinger, rt.PhaseOf(FingerContactHand.Right));
            Assert.AreEqual(0f, rt.Travelled(FingerContactHand.Right), 1e-6f, "new carrier starts from its own tip");

            TransferLogEntry passLine = default;
            for (int i = 0; i < rt.Log.Count; i++)
                if (rt.Log[i].Phase == TransferPhase.PassedToOtherFinger)
                    passLine = rt.Log[i];
            Assert.AreEqual(FingerContactFinger.Middle, passLine.CarrierFinger);
            StringAssert.Contains("pass_off", passLine.Reason);
        }

        [Test]
        public void CancelMidSlide_IsDrop()
        {
            var rt = new GLMH10101Runtime(0.06f);
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 3, 1.0) }, 1.0);
            rt.FeedTranslation(FingerContactHand.Left, 0.02f, 1.1);
            rt.Consume(new[] { Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Thumb, 3, 1.2) }, 1.2);

            Assert.AreEqual(TransferPhase.None, rt.PhaseOf(FingerContactHand.Left));
            Assert.AreEqual(TransferPhase.Dropped, rt.Log[rt.Log.Count - 1].Phase);
            StringAssert.Contains("dropped", rt.Log[rt.Log.Count - 1].Reason);
        }

        [Test]
        public void TranslationOnEmptyHand_IsRefused()
        {
            var rt = new GLMH10101Runtime(0.06f);
            Assert.IsFalse(rt.FeedTranslation(FingerContactHand.Left, 0.05f, 1.0));
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 4, 1.0) }, 1.0);
            rt.Consume(new[] { Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 4, 1.5) }, 1.5);
            Assert.IsFalse(rt.FeedTranslation(FingerContactHand.Left, 0.05f, 1.6),
                "translation after terminal is refused");
        }

        [Test]
        public void BothHands_IndependentScenarios()
        {
            var rt = new GLMH10101Runtime(0.06f);
            rt.Consume(new[]
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 5, 1.0),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Ring, 6, 1.0),
            }, 1.0);

            rt.FeedTranslation(FingerContactHand.Left, 0.06f, 1.2);
            Assert.AreEqual(TransferPhase.InPalm, rt.PhaseOf(FingerContactHand.Left));
            Assert.AreEqual(TransferPhase.OnFingertip, rt.PhaseOf(FingerContactHand.Right),
                "the other hand's scenario is independent");

            // Negative translation contributes nothing.
            rt.FeedTranslation(FingerContactHand.Right, -0.05f, 1.3);
            Assert.AreEqual(0f, rt.Travelled(FingerContactHand.Right), 1e-6f);
        }

        [Test]
        public void InvalidConstruction_AndNonFiniteTranslation()
        {
            Assert.Throws<System.ArgumentException>(() => new GLMH10101Runtime(0f));
            Assert.Throws<System.ArgumentException>(() => new GLMH10101Runtime(float.NaN));

            var rt = new GLMH10101Runtime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 7, 1.0) }, 1.0);
            Assert.Throws<System.ArgumentException>(
                () => rt.FeedTranslation(FingerContactHand.Left, float.PositiveInfinity, 1.1));
        }
    }
}
