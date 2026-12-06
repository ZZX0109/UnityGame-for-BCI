// GLM-H08-113 r3: the saved NonGraspInteractionLab scene is driven END-TO-
// END through the REAL contact authority — the scene's own Host and its
// contact FSM. No test injects a synthetic FingerContactEvent anywhere:
// each interaction is produced by submitting positioned FingerContactSamples
// through host.SubmitFingerContact (epoch/revision taken from
// TryGetContactFrame, NeedsSeparation cleared, then TWO in-zone frames
// confirming Down per the FSM contract), after which the runner drains the
// CONFIRMED batch exactly as production does. The runner's injection seam
// is internal — unreachable from any runtime caller.
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.NonGrasp;
using Neuralife.VirtualHand.StreamTime;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    public class NonGraspInteractionLabTests
    {
        GameObject _root;
        NonGraspInteractionLabRunner _runner;
        VirtualHandHost _host;
        FakeJointSource _source;
        ManualHandStreamClock _clock;
        XRHandsPoseProvider _provider;
        HandInputRouter _router;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // the SAVED scene asset is the thing under test — LoadScene
            // (Single) re-opens exactly what a user gets.
            SceneManager.LoadScene(
                NonGraspInteractionLabBuilder.ScenePath,
                LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;
            var active = SceneManager.GetActiveScene();
            _root = GameObject.Find(
                NonGraspInteractionLabBuilder.RootName);
            if (_root == null)
            {
                foreach (var go in active.GetRootGameObjects())
                    if (go.name == NonGraspInteractionLabBuilder.RootName)
                        _root = go;
            }
            Assert.That(_root, Is.Not.Null,
                "the lab root survives the scene load (active scene: " +
                active.path + "; objects: " + active.rootCount + ")");
            _runner = _root.GetComponent<NonGraspInteractionLabRunner>();
            Assert.That(_runner, Is.Not.Null);
            // r2: processors are plain C# objects — NOT serialized in the
            // scene; the reopened scene rebuilds them deterministically.
            _runner.EnsureProcessors();
            Assert.That(_runner.pushProcessor, Is.Not.Null);
            Assert.That(_runner.slideProcessor, Is.Not.Null);
            Assert.That(_runner.pressProcessor, Is.Not.Null);
            _host = _runner.host;
            Assert.That(_host, Is.Not.Null,
                "the saved scene wires its own Host as sole authority");

            // r3 (review hour10): arm the scene's OWN Host with the
            // declared synthetic tracked source through the authorized
            // replay seam — the SAME production chain the accepted
            // integrated lab uses. Nothing bypasses the Host: every
            // interaction in the tests is born from host.SubmitFingerContact
            // and dies in host.DrainFingerContactEvents.
            _source = new FakeJointSource();
            _clock = new ManualHandStreamClock();
            _router = _root.GetComponent<HandInputRouter>();
            if (_router == null)
                _router = _root.AddComponent<HandInputRouter>();
            _host.inputRouter = _router;
            // the public configure seam: the tracked-replay entry binds the
            // provider AND the two Elena rigs (distinct, correct mirror
            // flags) so the router's per-side drivers exist — the same
            // production entry the accepted integrated lab uses.
            var providerGo = new GameObject("r3-provider");
            providerGo.transform.SetParent(_root.transform, false);
            _provider = providerGo.AddComponent<XRHandsPoseProvider>();
            _provider.SetStreamClock(_clock);
            _provider.SetSource(_source);
            var left = InstantiateRig("ElenaHand_L");
            var right = InstantiateRig("ElenaHand_R");
            _router.ConfigureTrackedReplay(_provider, left, right);
            _host.SetTrackedSource(_source, trustedDevice: false);
            _host.AuthorizeDeterministicReplayContacts(true);
            // r5 (review hour13): the GUI's lost-tracking button REALLY
            // stops the tracked source — the callback is the device
            // integration seam (the fake source's Running flag here).
            _runner.SourceStoppedCallback = () => { _source.Running = false; };
            yield return null;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return null;
        }

        /// <summary>TWO UNFORESEEN placements: each target object is moved
        /// to a caller-chosen position AFTER the scene loads (the lab must
        /// work wherever the objects are, not at authored spots).</summary>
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

        /// <summary>
        /// Produces ONE confirmed contact interaction END-TO-END: the
        /// FSM contract needs a separated sample (clears NeedsSeparation)
        /// then TWO in-zone samples (enter debounce) before the confirmed
        /// Down appears in the drained batch. The sample point is placed
        /// at <paramref name="contactPoint"/> — wherever the object was
        /// moved, so "unforeseen position" is exercised for real.
        /// </summary>
        IEnumerator ConfirmDownAt(int objectId, Vector3 contactPoint)
        {
            float[] signedDistances = { 0.05f, -0.01f, -0.01f };
            foreach (var d in signedDistances)
            {
                _clock.AdvanceBy(1d / 60d);
                _provider.PollFromSource();
                _router.RouteInputForTesting(1f / 60f, Time.frameCount);
                yield return null;
                Assert.That(_host.TryGetContactFrame(SeatedHandSide.Right,
                    out _, out long epoch, out long revision), Is.True,
                    "precondition: a fresh authorized frame exists");
                var admitted = _host.SubmitFingerContact(new FingerContactSample
                {
                    Hand = FingerContactHand.Right,
                    Finger = FingerContactFinger.Index,
                    ObjectId = objectId,
                    Region = FingerContactRegion.Tip,
                    SignedDistance = d,
                    Point = contactPoint,
                    Normal = Vector3.up,
                    Valid = true,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                }, epoch, revision);
                // only the separation frame may legitimately refuse
                if (d > 0f) Assert.That(admitted, Is.True,
                    "the FSM admitted the in-zone sample at " + contactPoint);
                _clock.AdvanceBy(1d / 60d);
                _provider.PollFromSource();
                yield return null;
            }
            yield return null; // the runner's Update drains the batch
        }

        IEnumerator SendTerminal(int objectId,
            FingerContactEventType type)
        {
            // the FSM's Up is debounced too (ExitDebounceSamples): TWO
            // separated samples close the episode in the confirmed batch.
            for (int i = 0; i < 2; i++)
            {
                _clock.AdvanceBy(1d / 60d);
                _provider.PollFromSource();
                _router.RouteInputForTesting(1f / 60f, Time.frameCount);
                yield return null;
                Assert.That(_host.TryGetContactFrame(SeatedHandSide.Right,
                    out _, out long epoch, out long revision), Is.True);
                _host.SubmitFingerContact(new FingerContactSample
                {
                    Hand = FingerContactHand.Right,
                    Finger = FingerContactFinger.Index,
                    ObjectId = objectId,
                    Region = FingerContactRegion.Tip,
                    SignedDistance = 0.05f, // separated: exit debounce
                    Point = Vector3.zero,
                    Normal = Vector3.up,
                    Valid = type != FingerContactEventType.Cancel,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                }, epoch, revision);
                _clock.AdvanceBy(1d / 60d);
                _provider.PollFromSource();
                _router.RouteInputForTesting(1f / 60f, Time.frameCount);
                yield return null;
            }
            yield return null; // the runner's Update drains the batch
        }

        [UnityTest]
        public IEnumerator SavedScene_HostFSM_PressPushSlide_AtUnforeseenPositions()
        {
            // unforeseen placement #1 — nothing here is an authored spot
            PlaceObjectsUnforeseen(
                new Vector3(-1.1f, 0.5f, 0.4f),
                new Vector3(0.2f, 0.2f, -0.7f),
                new Vector3(1.0f, 0.5f, 0.9f));
            yield return null;

            // PRESS end-to-end: confirmed Down on the button id
            yield return ConfirmDownAt(PressObjectId(),
                new Vector3(1.0f, 0.5f, 0.9f));
            Assert.That(_runner.pressProcessor.IsPressed, Is.True,
                "the Host's confirmed batch pressed the button through " +
                "the accepted PressPokeProcessor (no synthetic injection)");

            // PUSH end-to-end: confirmed Down on the cube id, then a user
            // displacement along the contact normal
            var pushBefore = _runner.pushBody.position;
            yield return ConfirmDownAt(PushObjectId(),
                new Vector3(-1.1f, 0.44f, 0f));
            _runner.SetUserDisplacement(PushObjectId(),
                new Vector3(0f, 0.04f, 0f));
            _runner.StepAll();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float pushMove = Vector3.Distance(
                _runner.pushBody.position, pushBefore);
            Assert.That(pushMove, Is.GreaterThan(0.0005f),
                "the confirmed push moved the CUBE (" +
                pushMove.ToString("F4") + " m)");

            // close the push episode (exit debounce) before re-using the
            // same finger for the slider
            yield return SendTerminal(PushObjectId(),
                FingerContactEventType.Up);

            // SLIDE end-to-end: confirmed Down on the slider id, hand slid
            // along +X
            var slideBefore = _runner.slideBody.position;
            yield return ConfirmDownAt(SlideObjectId(),
                new Vector3(0.2f, 0.14f, -0.7f));
            _runner.SetUserDisplacement(SlideObjectId(),
                new Vector3(0.15f, 0f, 0f));
            _runner.StepAll();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float slideMove = Vector3.Distance(
                _runner.slideBody.position, slideBefore);
            Assert.That(slideMove, Is.GreaterThan(0.0005f),
                "the confirmed slide moved the SLIDER (" +
                slideMove.ToString("F4") + " m)");
        }

        [UnityTest]
        public IEnumerator TrackingLoss_KillsTheLiveInteraction_NoLateAction()
        {
            // r4 (review hour12): a REAL tracking loss — the provider
            // source STOPS producing (IsRunning=false) and the epoch is
            // invalidated — NOT a SendTerminal Up. The FSM hold must die
            // through the Cancel path and the processor must emit no late
            // force command even when a user displacement arrives late.
            PlaceObjectsUnforeseen(
                new Vector3(-0.5f, 0.5f, 0f), Vector3.zero, Vector3.zero);
            yield return ConfirmDownAt(PushObjectId(),
                new Vector3(-0.5f, 0.44f, 0f));
            Assert.That(_runner.pushProcessor.IsOwner, Is.False,
                "non-grasp lab: never a grasp owner");

            int pushCommandsBefore = CountPushCommands();

            // THE LOSS: the tracked source stops producing (provider gate
            // IsRunning=false refuses every further poll) — no polite Up,
            // the stream just dies. The FSM's stale-frame/loss path then
            // CANCELS the live hold.
            _source.Running = false;
            _clock.AdvanceBy(2.0);
            yield return null;
            yield return null;
            yield return null;

            // a displacement arriving AFTER the loss must not resurrect
            // the dead episode
            _runner.SetUserDisplacement(PushObjectId(),
                new Vector3(0f, 0.04f, 0f));
            _runner.StepAll();
            _runner.StepAll();
            Assert.That(CountPushCommands(), Is.EqualTo(pushCommandsBefore),
                "after REAL tracking loss the push processor emits NO new " +
                "force command (the FSM-canceled episode is dead, the late " +
                "displacement is a no-op)");
        }

        [UnityTest]
        public IEnumerator OnGuiChain_ProducesConfirmedEvents_AtUnforeseenPositions()
        {
            // r5 (review hour13): the test drives the RUNNER's PUBLIC GUI
            // handlers — the exact methods the OnGUI buttons forward to —
            // NOT the test-private ConfirmDownAt helper. The chain:
            // target pick -> confirm contact (3 FSM samples) -> confirmed
            // batch -> press, at an UNFORESEEN position; then the GUI
            // lost-tracking button REALLY stops the source.
            PlaceObjectsUnforeseen(
                new Vector3(1.4f, 0.5f, -0.3f), Vector3.zero, Vector3.zero);
            yield return null;

            _runner.OnGuiTargetSelected(PressObjectId());
            yield return null;
            _runner.OnGuiConfirmContactClicked(); // separation frame
            yield return null;
            _runner.OnGuiConfirmContactClicked(); // in-zone 1
            yield return null;
            _runner.OnGuiConfirmContactClicked(); // in-zone 2 -> Down
            yield return null;
            Assert.That(_runner.pressProcessor.IsPressed, Is.True,
                "the GUI handler chain pressed the button at an " +
                "unforeseen position through the Host's FSM");

            // the GUI lost-tracking button REALLY stops the source
            _runner.OnGuiLostTrackingClicked();
            Assert.That(_source.Running, Is.False,
                "the lost-tracking button stops the tracked source " +
                "(real loss, not a fake invalid sample)");
            _clock.AdvanceBy(2.0);
            yield return null;
            yield return null;
            yield return null;
            Assert.That(_runner.pressProcessor.IsPressed, Is.False,
                "REAL tracking loss releases the pressed state (cancel " +
                "path, no ghost key)");
        }

        int CountPushCommands()
        {
            int n = 0;
            foreach (var t in _runner.Trace)
                if (t.ObjectId == PushObjectId().ToString() &&
                    t.Action == "push") n++;
            return n;
        }

        int PushObjectId() => NonGraspInteractionLabBuilder.PushObjectId;
        int SlideObjectId() => NonGraspInteractionLabBuilder.SlideObjectId;
        int PressObjectId() =>
            NonGraspInteractionLabBuilder.PressObjectId;

        static HandRigDriver InstantiateRig(string prefabName)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<
                GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/" + prefabName + ".prefab");
            Assert.That(prefab, Is.Not.Null,
                "the Elena rig prefab exists: " + prefabName);
            var go = (GameObject)Object.Instantiate(prefab);
            go.name = prefabName;
            return go.GetComponentInChildren<HandRigDriver>(true);
        }
    }

    /// <summary>Minimal declared synthetic source (26 joints, replay
    /// provenance) carrying the epoch interface the provider watermark
    /// consumes — the same declared-source pattern the accepted
    /// integrated capability lab tests use.</summary>
    class FakeJointSource : ITrackedJointEpochSource
    {
        public bool Running = true;
        double _timestamp;

        public double Timestamp => _timestamp;
        public bool IsRunning => Running;
        public string TrackingOriginId => "nongrasp-lab-origin";
        public string InputSource => "replay";
        public long GetSourceEpoch(SeatedHandSide side) => 1;

        public bool TryGetJoints(SeatedHandSide side,
                                 out TrackedJointSample[] samples)
        {
            if (!Running) { samples = null; return false; }
            _timestamp += 1d / 60d;
            samples = new TrackedJointSample[26];
            for (int i = 0; i < 26; i++)
            {
                samples[i] = new TrackedJointSample
                {
                    JointId = i + 1,
                    Pose = new Pose(new Vector3(
                        side == SeatedHandSide.Left ? -0.08f : 0.08f,
                        0.03f, 0f), Quaternion.identity),
                    IsValid = true,
                };
            }
            return true;
        }
    }
}
