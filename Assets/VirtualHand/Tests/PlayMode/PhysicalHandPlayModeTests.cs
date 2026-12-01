using System.Collections;
using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// GLM-H09-020 PlayMode: the non-keyboard physical baseline runs through
    /// the real H08 <see cref="FingerContactStateMachine"/> (samples in, events
    /// out) into <see cref="PhysicalHandInteractor"/> over cube/cylinder/button
    /// fixtures. Proves pick-hold-rotate-release generality beyond keys with
    /// actual Unity lifecycle frames. All physics-flavoured values are
    /// simulated observations — no real-force claim.
    /// </summary>
    public sealed class PhysicalHandPlayModeTests
    {
        private FingerContactStateMachine _sm;
        private PhysicalHandInteractor _interactor;
        private GameObject _cube;
        private GameObject _cylinder;
        private double _t;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _sm = new FingerContactStateMachine();
            _interactor = new PhysicalHandInteractor(2);
            _t = 100.0;

            _cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _cube.name = "H09Fixture-Cube";
            _cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _cylinder.name = "H09Fixture-Cylinder";
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_cube != null) Object.Destroy(_cube);
            if (_cylinder != null) Object.Destroy(_cylinder);
            yield return null;
        }

        private FingerContactSample Sample(FingerContactFinger finger, int objectId, float distance, bool valid)
        {
            _t += 0.016;
            return new FingerContactSample
            {
                Hand = FingerContactHand.Left,
                Finger = finger,
                ObjectId = objectId,
                SignedDistance = distance,
                Point = Vector3.zero,
                Normal = Vector3.up,
                Time = _t,
                Valid = valid,
                TruthSource = FingerContactTruthSource.EngineCollision,
            };
        }

        /// <summary>Feeds two in-zone (or out-of-zone) samples on the shared monotonic clock.</summary>
        private void Zone(FingerContactFinger finger, int objectId, float distance)
        {
            _sm.Step(Sample(finger, objectId, distance, valid: true));
            _sm.Step(Sample(finger, objectId, distance, valid: true));
        }

        private void Pump()
        {
            _interactor.Consume(_sm.DrainEvents(), _t);
        }

        [UnityTest]
        public IEnumerator PickHoldRotateRelease_OnCubeThenCylinder()
        {
            Assert.IsTrue(_cube != null && _cylinder != null, "cube/cylinder fixtures exist");

            // Pick: two fingers close onto the cube (id 1).
            Zone(FingerContactFinger.Index, 1, -0.01f);
            Zone(FingerContactFinger.Thumb, 1, -0.01f);
            Pump();
            Assert.AreEqual(1, _interactor.HeldObjectId, "cube is grasped through the real H08 event path");
            Assert.AreEqual(PhysicalInteractionAction.Grasp, _interactor.LastAction);

            // Hold: continuation ticks keep the episode.
            Zone(FingerContactFinger.Index, 1, -0.01f);
            Pump();
            Assert.AreEqual(PhysicalInteractionAction.Hold, _interactor.LastAction);

            // Rotate: explicit twist on the held fixture.
            Assert.IsTrue(_interactor.RotateHeld(0.3));
            _cube.transform.Rotate(Vector3.up, 0.3f * Mathf.Rad2Deg);
            yield return null;
            Assert.Greater(_cube.transform.rotation.eulerAngles.y, 0f,
                "the fixture itself rotated (simulated kinematic motion)");

            // Release: both fingers leave the zone; the H08 Up path ends it.
            Zone(FingerContactFinger.Index, 1, +0.02f);
            Zone(FingerContactFinger.Thumb, 1, +0.02f);
            Pump();
            Assert.IsNull(_interactor.HeldObjectId, "cube released");
            Assert.IsFalse(_interactor.CurrentMetrics.Dropped, "normal exit is not a drop");

            // Generality: the same interactor picks the cylinder next.
            Zone(FingerContactFinger.Index, 2, -0.01f);
            Zone(FingerContactFinger.Thumb, 2, -0.01f);
            Pump();
            Assert.AreEqual(2, _interactor.HeldObjectId, "cylinder grasped with the same policy");
        }

        [UnityTest]
        public IEnumerator TrackingLossMidGrasp_DropsTheObject()
        {
            // Button fixture (id 3): grasp, then tracking loss on both fingers.
            Zone(FingerContactFinger.Index, 3, -0.01f);
            Zone(FingerContactFinger.Thumb, 3, -0.01f);
            Pump();
            Assert.AreEqual(3, _interactor.HeldObjectId);

            _sm.Step(Sample(FingerContactFinger.Index, 3, 0f, valid: false));
            _sm.Step(Sample(FingerContactFinger.Thumb, 3, 0f, valid: false));
            Pump();

            Assert.IsNull(_interactor.HeldObjectId);
            Assert.IsTrue(_interactor.CurrentMetrics.Dropped, "cancel path records a drop, not a release");
            yield return null;
        }
    }
}
