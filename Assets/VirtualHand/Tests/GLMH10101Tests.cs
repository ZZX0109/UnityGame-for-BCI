using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Manipulation;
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

        private static GLMH10101Runtime NewRuntime() => new GLMH10101Runtime(0.06f);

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

            Assert.IsFalse(rt.FeedTranslation(FingerContactHand.Left, rt.ObjectIdOf(FingerContactHand.Left) >= 0 ? rt.ObjectIdOf(FingerContactHand.Left) : DEFAULT_OBJ, 0.03f, Vector3.zero, Quaternion.identity, 1.1), "not yet at the palm");
            Assert.AreEqual(TransferPhase.SlidingToPalm, rt.PhaseOf(FingerContactHand.Left));
            Assert.AreEqual(0.03f, rt.Travelled(FingerContactHand.Left), 1e-5f);

            Assert.IsTrue(rt.FeedTranslation(FingerContactHand.Left, rt.ObjectIdOf(FingerContactHand.Left) >= 0 ? rt.ObjectIdOf(FingerContactHand.Left) : DEFAULT_OBJ, 0.03f, Vector3.zero, Quaternion.identity, 1.2), "palm arrival reported once");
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
            rt.FeedTranslation(FingerContactHand.Right, rt.ObjectIdOf(FingerContactHand.Right) >= 0 ? rt.ObjectIdOf(FingerContactHand.Right) : DEFAULT_OBJ, 0.05f, Vector3.zero, Quaternion.identity, 1.1);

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
            rt.FeedTranslation(FingerContactHand.Left, rt.ObjectIdOf(FingerContactHand.Left) >= 0 ? rt.ObjectIdOf(FingerContactHand.Left) : DEFAULT_OBJ, 0.02f, Vector3.zero, Quaternion.identity, 1.1);
            rt.Consume(new[] { Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Thumb, 3, 1.2) }, 1.2);

            Assert.AreEqual(TransferPhase.None, rt.PhaseOf(FingerContactHand.Left));
            Assert.AreEqual(TransferPhase.Dropped, rt.Log[rt.Log.Count - 1].Phase);
            StringAssert.Contains("dropped", rt.Log[rt.Log.Count - 1].Reason);
        }

        [Test]
        public void TranslationOnEmptyHand_IsRefused()
        {
            var rt = new GLMH10101Runtime(0.06f);
            Assert.IsFalse(rt.FeedTranslation(FingerContactHand.Left, rt.ObjectIdOf(FingerContactHand.Left) >= 0 ? rt.ObjectIdOf(FingerContactHand.Left) : DEFAULT_OBJ, 0.05f, Vector3.zero, Quaternion.identity, 1.0));
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 4, 1.0) }, 1.0);
            rt.Consume(new[] { Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 4, 1.5) }, 1.5);
            Assert.IsFalse(rt.FeedTranslation(FingerContactHand.Left, rt.ObjectIdOf(FingerContactHand.Left) >= 0 ? rt.ObjectIdOf(FingerContactHand.Left) : DEFAULT_OBJ, 0.05f, Vector3.zero, Quaternion.identity, 1.6),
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

            rt.FeedTranslation(FingerContactHand.Left, rt.ObjectIdOf(FingerContactHand.Left) >= 0 ? rt.ObjectIdOf(FingerContactHand.Left) : DEFAULT_OBJ, 0.06f, Vector3.zero, Quaternion.identity, 1.2);
            Assert.AreEqual(TransferPhase.InPalm, rt.PhaseOf(FingerContactHand.Left));
            Assert.AreEqual(TransferPhase.OnFingertip, rt.PhaseOf(FingerContactHand.Right),
                "the other hand's scenario is independent");

            // Negative translation contributes nothing.
            rt.FeedTranslation(FingerContactHand.Right, 6, -0.05f, Vector3.zero, Quaternion.identity, 1.3);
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
                () => rt.FeedTranslation(FingerContactHand.Left, 7, float.PositiveInfinity, Vector3.zero, Quaternion.identity, 1.1));
        }
        private const int DEFAULT_OBJ = -1;

        // ------------------------------------------------------------------
        // Rework r2: object binding, palm-pose trajectory, foreign cancel
        // ------------------------------------------------------------------

        [Test]
        public void R2_StaleForeignObjectCancel_DoesNotDropActiveCarry()
        {
            var rt = NewRuntime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0) }, 1.0);
            Assert.AreEqual(1, rt.ObjectIdOf(FingerContactHand.Left));

            rt.FeedTranslation(FingerContactHand.Left, 1, 0.02f, Vector3.zero, Quaternion.identity, 1.05);
            Assert.AreEqual(TransferPhase.SlidingToPalm, rt.PhaseOf(FingerContactHand.Left));

            // A cancel naming a DIFFERENT object (foreign/stale) is ignored.
            rt.Consume(new[] { Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Index, 99, 1.1) }, 1.1);
            Assert.AreEqual(TransferPhase.SlidingToPalm, rt.PhaseOf(FingerContactHand.Left),
                "a foreign-object cancel must not disturb the active carry");
        }

        [Test]
        public void R2_Trajectory_RecordsCoordinatePoseSamples()
        {
            var rt = NewRuntime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0) }, 1.0);

            rt.FeedTranslation(FingerContactHand.Left, 1, 0.02f, new Vector3(0.01f, 0.02f, 0.03f), Quaternion.Euler(10, 0, 0), 1.1);
            rt.FeedTranslation(FingerContactHand.Left, 1, 0.02f, new Vector3(0.01f, 0.04f, 0.03f), Quaternion.Euler(20, 0, 0), 1.2);
            rt.FeedTranslation(FingerContactHand.Left, 1, 0.02f, new Vector3(0.01f, 0.06f, 0.03f), Quaternion.Euler(30, 0, 0), 1.3);

            var traj = rt.TrajectoryOf(FingerContactHand.Left);
            Assert.AreEqual(3, traj.Count, "no fabricated anchor (r3); 3 fed samples only");
            Assert.AreEqual(1, traj[1].ObjectId);
            Assert.IsTrue(traj[2].Valid, "every R17 sample is valid through TryCreate");
            Assert.AreEqual(0.06f, traj[2].PalmRelativePositionM.y, 1e-5f, "the trajectory is a real coordinate path");
            Assert.AreEqual(30f, traj[2].PalmRelativeRotation.eulerAngles.x, 1e-3f);
            Assert.Greater(traj[2].TimestampS, traj[0].TimestampS, "monotonic time along the trajectory");
        }

        [Test]
        public void R3_NonMonotonicFeed_IsRefused()
        {
            var rt = NewRuntime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0) }, 1.0);
            // FeedTranslation returns true only on palm arrival; a sliding
            // sample is accepted (trajectory grows) but returns false.
            Assert.IsFalse(rt.FeedTranslation(FingerContactHand.Left, 1, 0.02f, new Vector3(0, 0.01f, 0), Quaternion.identity, 2.0));
            // Down at t=1.0 then feed at t=0.5 (older than the last accepted sample): refused.
            Assert.IsFalse(rt.FeedTranslation(FingerContactHand.Left, 1, 0.02f, new Vector3(0, 0.02f, 0), Quaternion.identity, 0.5),
                "a silently non-monotonic trajectory must be impossible");
            Assert.IsFalse(rt.FeedTranslation(FingerContactHand.Left, 1, 0.02f, new Vector3(0, 0.03f, 0), Quaternion.identity, 2.1));
            Assert.AreEqual(2, rt.TrajectoryOf(FingerContactHand.Left).Count, "only the two in-order samples are kept");
        }

        [Test]
        public void R2_FeedWithWrongObjectId_IsRefused()
        {
            var rt = NewRuntime();
            rt.Consume(new[] { Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 1, 1.0) }, 1.0);
            Assert.IsFalse(rt.FeedTranslation(FingerContactHand.Left, 999, 0.03f, Vector3.zero, Quaternion.identity, 1.1),
                "a translation for a foreign object id is refused");
            Assert.AreEqual(0f, rt.Travelled(FingerContactHand.Left), 1e-6f);
        }
    }
}
