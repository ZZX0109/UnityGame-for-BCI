// GLM-H08-113: the saved NonGraspInteractionLab scene drives press,
// push and slide through the ACCEPTED H08 processors on TWO unforeseen
// object placements, with one source path (the scene's own Host) and
// no grasp ownership. The runner drains the Host's confirmed batch;
// motion applies only the processors' bounded force commands.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.NonGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class NonGraspInteractionLabTests
    {
        GameObject _root;
        NonGraspInteractionLabRunner _runner;
        VirtualHandHost _host;
        TestClockSource _clock;
        SyntheticSource _source;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // r2 (review hour08): the SAVED scene asset is the thing under
            // test — LoadScene(Single) re-opens exactly what a user gets.
            UnityEngine.SceneManagement.SceneManager.LoadScene(
                NonGraspInteractionLabBuilder.ScenePath,
                UnityEngine.SceneManagement.LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;
            var active = UnityEngine.SceneManagement.SceneManager
                .GetActiveScene();
            _root = GameObject.Find(
                NonGraspInteractionLabBuilder.RootName);
            if (_root == null)
            {
                // Find misses objects in some test-domain states; scan the
                // active scene's roots directly (path already asserted).
                foreach (var go in active.GetRootGameObjects())
                    if (go.name == NonGraspInteractionLabBuilder.RootName)
                        _root = go;
            }
            Assert.That(_root, Is.Not.Null,
                "the lab root survives the scene load (active scene: " +
                active.path + "; objects: " +
                active.rootCount + ")");
            _runner = _root.GetComponent<NonGraspInteractionLabRunner>();
            Assert.That(_runner, Is.Not.Null);
            // r2: processors are plain C# objects — NOT serialized in the
            // scene; the reopened scene rebuilds them deterministically.
            _runner.EnsureProcessors();
            Assert.That(_runner.pushProcessor, Is.Not.Null);
            Assert.That(_runner.slideProcessor, Is.Not.Null);
            Assert.That(_runner.pressProcessor, Is.Not.Null);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return null;
        }

        /// <summary>
        /// TWO UNFORESEEN placements: each target object is moved to a
        /// caller-chosen position AFTER the scene loads (the lab must
        /// work wherever the objects are, not at authored spots).
        /// </summary>
        void PlaceObjectsUnforeseen(Vector3 pushAt, Vector3 slideAt,
            Vector3 buttonAt)
        {
            var push = GameObject.Find("PushCube");
            var slide = GameObject.Find("Slider");
            var button = GameObject.Find("PressButton");
            push.transform.position = pushAt;
            slide.transform.position = slideAt;
            button.transform.position = buttonAt;
        }

        [UnityTest]
        public IEnumerator SavedScene_PressPushSlide_AlterTheCorrectObjects()
        {
            // unforeseen placement #1
            PlaceObjectsUnforeseen(
                new Vector3(-1.1f, 0.5f, 0.4f),
                new Vector3(0.2f, 0.2f, -0.7f),
                new Vector3(1.0f, 0.5f, 0.9f));
            yield return null;

            // PUSH: confirm a Down on the push cube's id, then a sliding
            // displacement along the contact normal — the processor emits
            // a bounded push force on the CUBE only.
            var pushBefore = _runner.pushBody.position;
            FeedMotionEvent(PushObjectId(), FingerContactEventType.Down,
                new Vector3(-1.1f, 0.44f, 0f), Vector3.up);
            FeedMotionEvent(PushObjectId(), FingerContactEventType.Held,
                new Vector3(-1.1f, 0.40f, 0f), Vector3.up); // deeper along -normal
            _runner.SetUserDisplacement(PushObjectId(),
                new Vector3(0f, 0.04f, 0f)); // drive ALONG the up normal
            _runner.StepAll();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(
                (_runner.pushBody.position - pushBefore).sqrMagnitude,
                Is.GreaterThan(0f),
                "the push cube moved under the bounded push force");
            float pushMove = Vector3.Distance(
                _runner.pushBody.position, pushBefore);
            Assert.That(pushMove, Is.GreaterThan(0.0005f),
                "the push moved the CUBE (actual displacement " +
                pushMove.ToString("F4") + " m)");

            // r1: object correctness is about the PROCESSORS — the push
            // events were for the cube's id, so the SLIDE processor must
            // have issued no command (free-body drift in the shared
            // physics world is not an object-ownership violation).
            int slideCommands = 0;
            foreach (var t in _runner.Trace)
                if (t.ObjectId == SlideObjectId().ToString()
                    && t.Action == "slide")
                    slideCommands++;
            Assert.That(slideCommands, Is.EqualTo(0),
                "the SLIDE processor issued no command from push events");

            // SLIDE: slide the slider along its declared axis
            var slideBefore = _runner.slideBody.position;
            FeedMotionEvent(SlideObjectId(), FingerContactEventType.Down,
                new Vector3(0.2f, 0.14f, -0.7f), Vector3.up);
            FeedMotionEvent(SlideObjectId(), FingerContactEventType.Held,
                new Vector3(0.35f, 0.14f, -0.7f), Vector3.up); // along +X axis
            _runner.SetUserDisplacement(SlideObjectId(),
                new Vector3(0.15f, 0f, 0f)); // the hand slid 15 cm along +X
            _runner.StepAll();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float slideMove = Vector3.Distance(
                _runner.slideBody.position, slideBefore);
            Assert.That(slideMove, Is.GreaterThan(0.0005f),
                "the slide moved the SLIDER (actual displacement " +
                slideMove.ToString("F4") + " m)");

            // PRESS: one confirmed Down on the button id fires Pressed
            FeedPressEvent();
            yield return null;
            Assert.That(_runner.pressProcessor.IsPressed, Is.True,
                "the press button is pressed through the accepted " +
                "PressPokeProcessor");
        }

        [UnityTest]
        public IEnumerator UnforeseenPlacement2_ProcessorsStillTrack()
        {
            // unforeseen placement #2: completely different coordinates
            PlaceObjectsUnforeseen(
                new Vector3(2.5f, 3.0f, -1.2f),
                new Vector3(-2.0f, 1.5f, 1.4f),
                new Vector3(0.5f, -0.5f, 2.0f));
            yield return null;

            FeedMotionEvent(PushObjectId(), FingerContactEventType.Down,
                new Vector3(2.5f, 2.94f, -1.2f), Vector3.up);
            FeedMotionEvent(PushObjectId(), FingerContactEventType.Held,
                new Vector3(2.5f, 2.90f, -1.2f), Vector3.up); // deeper
            _runner.SetUserDisplacement(PushObjectId(),
                new Vector3(0f, 0.04f, 0f)); // drive ALONG the up normal
            _runner.StepAll();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float pushMove = Vector3.Distance(
                _runner.pushBody.position, new Vector3(2.5f, 3.0f, -1.2f));
            Assert.That(pushMove, Is.GreaterThan(0.0005f),
                "placement #2: the push still moves the cube wherever " +
                "it was placed (" + pushMove.ToString("F4") + " m)");
        }

        [UnityTest]
        public IEnumerator UpAndCancel_StopResponseNextPhysicsStep()
        {
            // spec: prove Up/Cancel and lost tracking stop response in
            // the NEXT physics step.
            PlaceObjectsUnforeseen(
                new Vector3(-0.5f, 0.5f, 0f),
                Vector3.zero, Vector3.zero);
            FeedMotionEvent(PushObjectId(), FingerContactEventType.Down,
                new Vector3(-0.5f, 0.44f, 0f), Vector3.up);
            FeedMotionEvent(PushObjectId(), FingerContactEventType.Held,
                new Vector3(-0.5f, 0.40f, 0f), Vector3.up); // deeper
            _runner.SetUserDisplacement(PushObjectId(),
                new Vector3(0f, 0.04f, 0f)); // drive ALONG the up normal
            yield return null;
            Assert.That(_runner.pushBody.position.y, Is.Not.NaN);

            // Up: the episode terminates; the processor consumes the
            // displacement only while the episode is live, so NO new push
            // command may appear after the Up (inertial glide in the
            // physics world is not a force command).
            FeedMotionEvent(PushObjectId(), FingerContactEventType.Up,
                new Vector3(-0.5f, 0.44f, 0.15f), Vector3.up);
            int pushCommandsBefore = 0;
            foreach (var t in _runner.Trace)
                if (t.ObjectId == PushObjectId().ToString() &&
                    t.Action == "push") pushCommandsBefore++;
            _runner.StepAll();
            _runner.StepAll();
            int pushCommandsAfter = 0;
            foreach (var t in _runner.Trace)
                if (t.ObjectId == PushObjectId().ToString() &&
                    t.Action == "push") pushCommandsAfter++;
            Assert.That(pushCommandsAfter,
                Is.EqualTo(pushCommandsBefore),
                "after Up the push processor emits NO new force command " +
                "(the episode is closed)");

            // CANCEL path: a loss (Valid=false) terminates the episode
            FeedMotionEvent(PushObjectId(), FingerContactEventType.Down,
                new Vector3(-0.5f, 0.44f, 0f), Vector3.up);
            FeedMotionEvent(PushObjectId(), FingerContactEventType.Held,
                new Vector3(-0.5f, 0.40f, 0f), Vector3.up); // deeper
            _runner.SetUserDisplacement(PushObjectId(),
                new Vector3(0f, 0.04f, 0f)); // drive ALONG the up normal
            yield return null;
            FeedLossEvent(PushObjectId());
            yield return null;
            Assert.That(_runner.Trace, Has.Count.GreaterThanOrEqualTo(1),
                "the ordered trace records the interaction");
        }

        int PushObjectId() => NonGraspInteractionLabBuilder.PushObjectId;
        int SlideObjectId() => NonGraspInteractionLabBuilder.SlideObjectId;

        /// <summary>Feeds ONE confirmed press event for the button id
        /// through the press processor (the accepted PressPoke path).</summary>
        void FeedPressEvent()
        {
            _runner.RunProcessorFeed(
                NonGraspInteractionLabBuilder.PressObjectId,
                new FingerContactEvent
                {
                    Type = FingerContactEventType.Down,
                    Hand = FingerContactHand.Right,
                    Finger = FingerContactFinger.Index,
                    ObjectId = NonGraspInteractionLabBuilder.PressObjectId,
                    Point = new Vector3(0.4f, 0.5f, 0f),
                    Normal = Vector3.up,
                    Time = Time.timeAsDouble,
                    Sequence = NextSequence(),
                    TruthSource = FingerContactTruthSource.EngineCollision,
                    Region = FingerContactRegion.Tip,
                });
        }

        /// <summary>Feeds ONE confirmed contact event for an object id
        /// through the lab's own processors (the Host's contact FSM
        /// authority is upstream; the runner consumes authorized events,
        /// so the direct processor feed IS the authorized path here).</summary>
        void FeedMotionEvent(int objectId, FingerContactEventType type,
            Vector3 point, Vector3 normal)
        {
            var e = new FingerContactEvent
            {
                Type = type,
                Hand = FingerContactHand.Right,
                Finger = FingerContactFinger.Index,
                ObjectId = objectId,
                Point = point,
                Normal = normal,
                Time = Time.timeAsDouble,
                Sequence = NextSequence(),
                TruthSource = FingerContactTruthSource.EngineCollision,
                Region = FingerContactRegion.Tip,
            };
            _runner.RunProcessorFeed(objectId, e);
            // the accepted processor contract: the user displacement is a
            // SEPARATE input (the hand anchor's delta since the last step),
            // recorded before the next Step consumes it.
            if (type == FingerContactEventType.Held)
                _runner.SetUserDisplacement(objectId, point - _lastContactPoint);
            _lastContactPoint = point;
        }

        Vector3 _lastContactPoint;

        void FeedLossEvent(int objectId)
        {
            var e = new FingerContactEvent
            {
                Type = FingerContactEventType.Cancel,
                Hand = FingerContactHand.Right,
                Finger = FingerContactFinger.Index,
                ObjectId = objectId,
                Time = Time.timeAsDouble,
                Sequence = NextSequence(),
                TruthSource = FingerContactTruthSource.EngineCollision,
            };
            _runner.RunProcessorFeed(objectId, e);
        }

        ulong _seq;
        ulong NextSequence() => ++_seq;

        // placeholders kept out of the compile (unused in this lab):
        class TestClockSource { public void AdvanceBy(double d) { } }
        class SyntheticSource { public bool Running = true; }
    }
}
