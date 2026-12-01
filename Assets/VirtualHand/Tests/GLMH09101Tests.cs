using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H09-101 targeted EditMode tests: finger-driven grasp scenarios
    /// (pinch / tripod / lateral / cylinder / sphere / hook) over the accepted
    /// BimanualGraspCoordinator, with size compatibility and success/failure
    /// logging. Deterministic: no physics, fixed event streams.
    /// </summary>
    public class GLMH09101Tests
    {
        private static ulong _seq;

        private static FingerContactEvent Ev(FingerContactEventType type, FingerContactHand hand,
            FingerContactFinger finger, int objectId, double t,
            FingerContactCancelReason reason = FingerContactCancelReason.None)
        {
            _seq++;
            return new FingerContactEvent
            {
                Type = type, Hand = hand, Finger = finger, ObjectId = objectId,
                Point = Vector3.zero, Normal = Vector3.up, Time = t,
                Sequence = _seq, TruthSource = FingerContactTruthSource.EngineCollision,
                CancelReason = reason,
            };
        }

        private static GLMH09101Runtime NewRuntime()
        {
            return new GLMH09101Runtime(new[]
            {
                GraspObjectFixture.Cylinder(1, 0.05f),            // small cylinder: pinch/tripod/power/hook
                GraspObjectFixture.Cylinder(2, 0.09f),            // big cylinder: power/hook only
                GraspObjectFixture.Sphere(3, 0.04f),              // small sphere: pinch/tripod
                GraspObjectFixture.FlatCard(4, 0.002f),           // card: lateral pinch
                GraspObjectFixture.HookBar(5, 0.03f),             // bar: hook only
            });
        }

        private static void GraspStream(List<FingerContactEvent> batch, FingerContactHand hand,
            int objectId, params FingerContactFinger[] fingers)
        {
            foreach (var finger in fingers)
                batch.Add(Ev(FingerContactEventType.Down, hand, finger, objectId, 1.0 + 0.01 * batch.Count));
        }

        [Test]
        public void Pinch_OnSmallCylinder_Succeeds()
        {
            var rt = NewRuntime();
            var batch = new List<FingerContactEvent>();
            GraspStream(batch, FingerContactHand.Left, 1, FingerContactFinger.Thumb, FingerContactFinger.Index);
            rt.Consume(batch);

            Assert.AreEqual(1, rt.HeldObject(FingerContactHand.Left));
            Assert.AreEqual(1, rt.Log.Count, "one acquisition line");
            Assert.IsTrue(rt.Log[0].Success);
            Assert.AreEqual("acquired", rt.Log[0].Reason);
            Assert.AreEqual(GraspShape.Pinch, rt.Log[0].Shape);
        }

        [Test]
        public void Tripod_And_PowerCylinder_OnBigCylinder()
        {
            var rt = NewRuntime();

            var batch = new List<FingerContactEvent>();
            GraspStream(batch, FingerContactHand.Left, 2, FingerContactFinger.Thumb,
                FingerContactFinger.Index, FingerContactFinger.Middle);
            rt.Consume(batch);
            Assert.AreEqual(2, rt.HeldObject(FingerContactHand.Left));
            Assert.AreEqual(GraspShape.Tripod, rt.Log[0].Shape);
            Assert.IsTrue(rt.Log[0].Success, "tripod is allowed on the 9 cm cylinder");

            // Release, then a whole-hand power wrap.
            var up = new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Thumb, 2, 2.0),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 2, 2.0),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Middle, 2, 2.0),
            };
            rt.Consume(up);
            Assert.IsNull(rt.HeldObject(FingerContactHand.Left));
            Assert.AreEqual("released", rt.Log[1].Reason);

            var power = new List<FingerContactEvent>();
            GraspStream(power, FingerContactHand.Left, 2, FingerContactFinger.Thumb, FingerContactFinger.Index,
                FingerContactFinger.Middle, FingerContactFinger.Ring);
            rt.Consume(power);
            Assert.AreEqual(2, rt.HeldObject(FingerContactHand.Left));
            Assert.AreEqual(GraspShape.PowerCylinder, rt.Log[2].Shape, "cylinder fixture classifies as cylinder grasp");
            Assert.IsTrue(rt.Log[2].Success);
        }

        [Test]
        public void PowerSphere_OnSphereFixture()
        {
            var rt = NewRuntime();
            var batch = new List<FingerContactEvent>();
            GraspStream(batch, FingerContactHand.Right, 3, FingerContactFinger.Thumb, FingerContactFinger.Index,
                FingerContactFinger.Middle, FingerContactFinger.Ring);
            rt.Consume(batch);

            Assert.AreEqual(3, rt.HeldObject(FingerContactHand.Right));
            Assert.AreEqual(GraspShape.PowerSphere, rt.Log[0].Shape,
                "sphere fixture re-classifies a 4-finger wrap as a sphere grasp");
        }

        [Test]
        public void LateralPinch_OnCardFixture()
        {
            var rt = NewRuntime();
            var batch = new List<FingerContactEvent>();
            GraspStream(batch, FingerContactHand.Left, 4, FingerContactFinger.Thumb, FingerContactFinger.Index);
            rt.Consume(batch);

            Assert.AreEqual(4, rt.HeldObject(FingerContactHand.Left));
            Assert.AreEqual(GraspShape.LateralPinch, rt.Log[0].Shape, "card grasp is lateral by fixture declaration");
            Assert.IsTrue(rt.Log[0].Success);
        }

        [Test]
        public void Hook_FingersOnly_CarriesTheBar()
        {
            var rt = NewRuntime();
            var batch = new List<FingerContactEvent>();
            GraspStream(batch, FingerContactHand.Left, 5, FingerContactFinger.Index, FingerContactFinger.Middle,
                FingerContactFinger.Ring, FingerContactFinger.Little);
            rt.Consume(batch);

            Assert.AreEqual(5, rt.HeldObject(FingerContactHand.Left), "fingers-only set acquires the hook bar");
            Assert.AreEqual(GraspShape.Hook, rt.Log[0].Shape);
            Assert.IsTrue(rt.Log[0].Success);
        }

        [Test]
        public void SizeTooSmall_ForPower_IsLoggedFailureButNoAcquisition()
        {
            // 2 cm sphere: a power wrap is geometrically impossible at this
            // size (below MinPowerDiameter), though pinch/tripod/hook fit.
            var rt = new GLMH09101Runtime(new[] { GraspObjectFixture.Sphere(9, 0.02f) });
            var batch = new List<FingerContactEvent>();
            GraspStream(batch, FingerContactHand.Left, 9, FingerContactFinger.Thumb, FingerContactFinger.Index,
                FingerContactFinger.Middle, FingerContactFinger.Ring);
            rt.Consume(batch);

            // The coordinator still acquires (3+ fingers), but the scenario
            // layer logs the shape as not allowed for the tiny fixture.
            Assert.AreEqual(9, rt.HeldObject(FingerContactHand.Left));
            Assert.AreEqual(1, rt.Log.Count);
            Assert.AreEqual(GraspShape.PowerSphere, rt.Log[0].Shape);
            Assert.IsFalse(rt.Log[0].Success, "shape-not-allowed is a logged failure");
            Assert.AreEqual("shape_not_allowed", rt.Log[0].Reason);
        }

        [Test]
        public void FailedAttempt_NoPolicySatisfied_IsLogged()
        {
            var rt = NewRuntime();
            // One finger on the bar: hook needs all four fingers — fails.
            var batch = new List<FingerContactEvent>();
            GraspStream(batch, FingerContactHand.Left, 5, FingerContactFinger.Index);
            var up = new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 5, 2.0),
            };
            rt.Consume(batch);
            rt.Consume(up);

            Assert.IsNull(rt.HeldObject(FingerContactHand.Left));
            Assert.AreEqual(1, rt.Log.Count, "exactly one failure line");
            Assert.IsFalse(rt.Log[0].Success);
            Assert.AreEqual("no_policy_satisfied", rt.Log[0].Reason);
        }

        [Test]
        public void TrackingLoss_MidGrasp_IsCancelledRelease()
        {
            var rt = NewRuntime();
            var batch = new List<FingerContactEvent>();
            GraspStream(batch, FingerContactHand.Right, 1, FingerContactFinger.Thumb, FingerContactFinger.Index);
            rt.Consume(batch);
            Assert.AreEqual(1, rt.HeldObject(FingerContactHand.Right));

            var loss = new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Cancel, FingerContactHand.Right, FingerContactFinger.Thumb, 1, 3.0),
                Ev(FingerContactEventType.Cancel, FingerContactHand.Right, FingerContactFinger.Index, 1, 3.0),
            };
            rt.Consume(loss);

            Assert.IsNull(rt.HeldObject(FingerContactHand.Right));
            Assert.AreEqual(2, rt.Log.Count);
            Assert.AreEqual("cancelled", rt.Log[1].Reason);
            Assert.IsTrue(rt.Log[1].Success, "the release itself succeeded (logged as a cancel, not a failure)");
        }

        [Test]
        public void BothHands_IndependentObjects()
        {
            var rt = NewRuntime();
            var batch = new List<FingerContactEvent>();
            GraspStream(batch, FingerContactHand.Left, 1, FingerContactFinger.Thumb, FingerContactFinger.Index);
            GraspStream(batch, FingerContactHand.Right, 3, FingerContactFinger.Thumb, FingerContactFinger.Index);
            rt.Consume(batch);

            Assert.AreEqual(1, rt.HeldObject(FingerContactHand.Left));
            Assert.AreEqual(3, rt.HeldObject(FingerContactHand.Right));
            Assert.AreEqual(2, rt.Log.Count, "both acquisitions logged");
            Assert.IsTrue(rt.Log[0].Success && rt.Log[1].Success);
        }

        [Test]
        public void ReleaseOfNeverGraspedObject_DoesNotLogGhostTerminals()
        {
            var rt = NewRuntime();
            // Down then Up for a single finger on object 2 (power-only size, one finger can't grasp).
            var batch = new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 2, 1.0),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Thumb, 2, 1.5),
            };
            rt.Consume(batch);
            rt.Consume(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Thumb, 2, 1.6),
            });

            Assert.IsNull(rt.HeldObject(FingerContactHand.Left));
            Assert.AreEqual(1, rt.Log.Count, "one failed attempt; the duplicate Up is not a ghost terminal");
            Assert.IsFalse(rt.Log[0].Success);
        }
    }
}
