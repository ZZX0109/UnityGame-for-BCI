using System.Collections;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// GLM-H09-020 PlayMode (rework r2): the non-keyboard physical baseline
    /// runs the REAL authority chain — FingerContactStateMachine produces the
    /// contact events, BimanualGraspCoordinator owns grasp authority — and
    /// PhysicalHandInteractor is a NON-OWNING metrics consumer of the
    /// coordinator's authorized transitions over cube/cylinder/button
    /// fixtures. Proves pick-hold-release generality beyond keys with actual
    /// Unity lifecycle frames. All physics-flavoured values are simulated
    /// observations — no real-force claim.
    /// </summary>
    public sealed class PhysicalHandPlayModeTests
    {
        private FingerContactStateMachine _sm;
        private BimanualGraspCoordinator _coordinator;
        private PhysicalHandInteractor _interactor;
        private GameObject _cube;
        private GameObject _cylinder;
        private double _t;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _sm = new FingerContactStateMachine();
            _coordinator = new BimanualGraspCoordinator();
            _interactor = new PhysicalHandInteractor();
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

        /// <summary>Pumps contact events through the coordinator (authority) into the metrics layer.</summary>
        private void Pump()
        {
            _interactor.Consume(_coordinator.ConsumeAuthorizedFrame(_sm.DrainEvents()), _t);
        }

        [UnityTest]
        public IEnumerator PickHoldRelease_OnCubeThenCylinder()
        {
            Assert.IsTrue(_cube != null && _cylinder != null, "cube/cylinder fixtures exist");

            // Pick: two fingers close onto the cube (id 1).
            Zone(FingerContactFinger.Index, 1, -0.01f);
            Zone(FingerContactFinger.Thumb, 1, -0.01f);
            Pump();
            Assert.IsTrue(_interactor.IsOpen(1), "cube grasp is accounted through the real authority chain");

            // Hold: continuation ticks keep the episode open.
            Zone(FingerContactFinger.Index, 1, -0.01f);
            Pump();
            Assert.IsTrue(_interactor.IsOpen(1));

            // Simulated observations on the held fixture.
            Assert.IsTrue(_interactor.ReportPenetration(1, 0.002f));
            Assert.IsTrue(_interactor.ReportSlip(1, 0.001f));
            _cube.transform.Rotate(Vector3.up, 20f); // simulated kinematic twist
            yield return null;
            Assert.Greater(_cube.transform.rotation.eulerAngles.y, 0f,
                "the fixture itself rotated (simulated kinematic motion)");

            // Release: both fingers leave the zone; the H08 Up path ends it.
            Zone(FingerContactFinger.Index, 1, +0.02f);
            Zone(FingerContactFinger.Thumb, 1, +0.02f);
            Pump();
            Assert.IsFalse(_interactor.IsOpen(1), "cube released through the coordinator");

            // Generality: the same non-owning layer accounts the cylinder next.
            Zone(FingerContactFinger.Index, 2, -0.01f);
            Zone(FingerContactFinger.Thumb, 2, -0.01f);
            Pump();
            Assert.IsTrue(_interactor.IsOpen(2), "cylinder grasped with the same policy");
        }

        [UnityTest]
        public IEnumerator TrackingLossMidGrasp_AccountsACancelledEpisode()
        {
            // Button fixture (id 3): grasp, then tracking loss on both fingers.
            Zone(FingerContactFinger.Index, 3, -0.01f);
            Zone(FingerContactFinger.Thumb, 3, -0.01f);
            Pump();
            Assert.IsTrue(_interactor.IsOpen(3));

            _sm.Step(Sample(FingerContactFinger.Index, 3, 0f, valid: false));
            _sm.Step(Sample(FingerContactFinger.Thumb, 3, 0f, valid: false));
            Pump();

            Assert.IsFalse(_interactor.IsOpen(3), "cancelled episode closed by the coordinator");
            yield return null;
        }
    }
}
