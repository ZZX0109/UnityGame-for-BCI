using System.Collections;
using System.Collections.Generic;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class GeometricGraspPhysicsTests
    {
        const int ObjectId = 901;

        Scene _scene;
        Scene _previousScene;
        PhysicalGraspBody _body;
        PhysicalGraspExecutor _executor;
        ulong _sequence;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _previousScene = SceneManager.GetActiveScene();
            _scene = SceneManager.CreateScene("H09-Physics-" + System.Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            Assert.That(SceneManager.SetActiveScene(_scene), Is.True);

            var bodyObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bodyObject.name = "H09-Geometry-Gate-Body";
            SceneManager.MoveGameObjectToScene(bodyObject, _scene);
            var rigidbody = bodyObject.AddComponent<Rigidbody>();
            _body = bodyObject.AddComponent<PhysicalGraspBody>();
            _body.objectId = ObjectId;
            _body.body = rigidbody;
            _body.colliders = new[] { bodyObject.GetComponent<Collider>() };

            var executorObject = new GameObject("H09-Physical-Grasp-Executor");
            executorObject.SetActive(false);
            SceneManager.MoveGameObjectToScene(executorObject, _scene);
            _executor = executorObject.AddComponent<PhysicalGraspExecutor>();
            _executor.initializeOnAwake = false;
            _executor.physicsStepInFixedUpdate = false;
            executorObject.SetActive(true);
            _executor.Initialize(new[] { _body });
            _sequence = 0;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_executor != null)
                _executor.ReleaseAll();
            if (_previousScene.IsValid() && _previousScene.isLoaded)
                SceneManager.SetActiveScene(_previousScene);
            if (_scene.IsValid() && _scene.isLoaded)
                yield return SceneManager.UnloadSceneAsync(_scene);
        }

        [UnityTest]
        public IEnumerator RejectedParallelTouch_CreatesNoCoordinatorOrPhysicsBinding()
        {
            var coordinator = new BimanualGraspCoordinator(useGeometricCandidateGate: true);
            var mapper = new GraspConstraintCommandMapper(_executor);
            var emitted = new List<GraspTransition>();
            GraspCandidate refusal = null;
            coordinator.GeometricCandidateRefused += candidate => refusal = candidate;
            coordinator.TransitionEmitted += transition =>
            {
                emitted.Add(transition);
                var objectPose = new Pose(_body.body.position, _body.body.rotation);
                var anchorPose = new Pose(_body.transform.position, _body.transform.rotation);
                var observation = new GraspConstraintObservation(
                    new GraspObservationIdentity(transition.OwnerHand, 1,
                        (long)transition.TransitionSequence), objectPose, anchorPose);
                mapper.Submit(transition, observation);
            };

            coordinator.ConsumeAuthorizedEvents(new[]
            {
                Contact(FingerContactFinger.Thumb, Vector3.zero),
                Contact(FingerContactFinger.Index, Vector3.right * 0.02f),
            });

            Assert.That(refusal, Is.Not.Null);
            Assert.That(refusal.IsGrasp, Is.False);
            Assert.That(coordinator.TryGetOwner(ObjectId, out _), Is.False);
            Assert.That(emitted, Is.Empty,
                "a refused candidate must not produce an acquisition transition");
            Assert.That(mapper.CurrentBindingCount, Is.Zero);
            Assert.That(_executor.ActiveBindingCount, Is.Zero);
            Assert.That(_executor.TryGetBinding(ObjectId, out _), Is.False);
            Assert.That(_body.GetComponents<ConfigurableJoint>(), Is.Empty,
                "without an owner transition, no physics joint may be created");
            yield return null;
        }

        FingerContactEvent Contact(FingerContactFinger finger, Vector3 point)
        {
            return new FingerContactEvent
            {
                Type = FingerContactEventType.Down,
                Hand = FingerContactHand.Left,
                Finger = finger,
                ObjectId = ObjectId,
                Point = point,
                Normal = Vector3.forward,
                Time = _sequence * 0.02,
                Sequence = ++_sequence,
                TruthSource = FingerContactTruthSource.ExternalTruth,
                Region = FingerContactRegion.Tip,
            };
        }
    }
}
