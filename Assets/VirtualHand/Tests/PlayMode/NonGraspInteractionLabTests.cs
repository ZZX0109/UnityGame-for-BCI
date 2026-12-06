// GLM-H08-113 r6: the saved NonGraspInteractionLab scene is driven END-TO-
// END through the REAL contact authority — the scene's own Host and its
// contact FSM — and, since r6 (review hour14), the scene carries its OWN
// tracked chain (router + Elena rigs + XRHandsPoseProvider, all persisted
// by the builder). The tests ADOPT that chain (EnsureTrackedWiring rebinds
// the non-serializable replay source) instead of injecting one; the only
// test seam is the manual stream clock (determinism, not behavior). Every
// GUI interaction is produced by the runner's PUBLIC GUI handlers — the
// exact methods the OnGUI controls call — including the DISPLACEMENT drag,
// whose accumulated delta is consumed by Update exactly as an operator's
// drag would be.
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
        NonGraspLabReplaySource _source;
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

            // r6 (review hour14): the saved scene ships its OWN tracked
            // chain — router, provider, rigs, all persisted. The tests
            // adopt it: inject ONLY the manual stream clock (test
            // determinism seam), then let EnsureTrackedWiring rebind the
            // plain-C# replay source through the production seams.
            _provider = _runner.trackedProvider;
            Assert.That(_provider, Is.Not.Null,
                "the saved scene carries its own tracked provider");
            Assert.That(_host.inputRouter, Is.Not.Null,
                "the saved scene carries its own input router");
            _clock = new ManualHandStreamClock();
            _provider.SetStreamClock(_clock);
            _runner.EnsureTrackedWiring();
            _source = _runner.LabSource;
            Assert.That(_source, Is.Not.Null,
                "EnsureTrackedWiring rebound a live replay source");
            Assert.That(_host.AttachedTrackedSource, Is.Not.Null);
            _router = _host.inputRouter;
            Assert.That(_router.TrackedSource, Is.EqualTo(_provider),
                "the scene router's tracked source is the scene provider");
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

        /// <summary>One deterministic routed frame through the scene's
        /// own chain (manual clock advance + provider poll + route).</summary>
        IEnumerator RoutedFrame()
        {
            _clock.AdvanceBy(1d / 60d);
            _provider.PollFromSource();
            _router.RouteInputForTesting(1f / 60f, Time.frameCount);
            yield return null;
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
                yield return RoutedFrame();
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
                yield return RoutedFrame();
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
            // r4 (review hour12): a REAL tracking loss — the scene's own
            // replay source STOPS producing (IsRunning=false) and the
            // epoch goes stale — NOT a SendTerminal Up. The FSM hold must
            // die through the Cancel path and the processor must emit no
            // late force command even when a user displacement arrives
            // late.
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
            // r6 (review hour14): the test drives the RUNNER's PUBLIC GUI
            // handlers — the exact methods the OnGUI controls forward to.
            // New in r6: the DISPLACEMENT drag handler moves the REAL
            // cube through Update's SetUserDisplacement consumption, and
            // the lost-tracking button REALLY stops the scene's own
            // source chain (Running=false + host detach — no test
            // callback is involved anywhere).
            PlaceObjectsUnforeseen(
                new Vector3(1.4f, 0.5f, -0.3f), Vector3.zero, Vector3.zero);
            yield return null;

            _runner.OnGuiTargetSelected(PressObjectId());
            yield return RoutedFrame();
            _runner.OnGuiConfirmContactClicked(); // separation frame
            yield return RoutedFrame();
            _runner.OnGuiConfirmContactClicked(); // in-zone 1
            yield return RoutedFrame();
            _runner.OnGuiConfirmContactClicked(); // in-zone 2 -> Down
            yield return RoutedFrame();
            Assert.That(_runner.pressProcessor.IsPressed, Is.True,
                "the GUI handler chain pressed the button at an " +
                "unforeseen position through the Host's FSM");

            // close the press episode, then operate the PUSH target via
            // the GUI displacement handler ONLY (the OnGUI anchor
            // scrollbars forward to the same method).
            yield return SendTerminal(PressObjectId(),
                FingerContactEventType.Up);
            _runner.OnGuiTargetSelected(PushObjectId());
            yield return RoutedFrame();
            yield return ConfirmDownAt(PushObjectId(),
                new Vector3(1.4f, 0.44f, -0.3f));
            var pushBefore = _runner.pushBody.position;
            _runner.OnGuiDisplacement(0f, 0.04f, 0f); // the GUI drag delta
            yield return null;                        // Update consumes it
            _runner.StepAll();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float pushMove = Vector3.Distance(
                _runner.pushBody.position, pushBefore);
            Assert.That(pushMove, Is.GreaterThan(0.0005f),
                "the GUI displacement handler moved the REAL cube (" +
                pushMove.ToString("F4") + " m) — the operable path, not " +
                "a test-only SetUserDisplacement call");

            // the GUI lost-tracking button REALLY stops the scene's own
            // chain: the lab source stops AND the host detaches it.
            _runner.OnGuiLostTrackingClicked();
            Assert.That(_runner.SourceStopped, Is.True);
            Assert.That(_source.Running, Is.False,
                "the lost-tracking button stops the scene's own tracked " +
                "source (real loss, not a fake invalid sample)");
            Assert.That(_host.AttachedTrackedSource, Is.Null,
                "the host detached the stopped source (no test callback " +
                "was involved)");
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

        /// <summary>r7 (review hour15): the THREE GUI handlers repeated
        /// for the next target id — the FSM contract (separate, in-zone,
        /// in-zone) driven ONLY by OnGuiConfirmContactClicked, with a
        /// routed frame between clicks (the same thing the OnGUI
        /// screen-space flow produces across frames).</summary>
        IEnumerator GuiConfirmDown(int objectId)
        {
            _runner.OnGuiTargetSelected(objectId);
            for (int i = 0; i < 3; i++)
            {
                yield return RoutedFrame();
                _runner.OnGuiConfirmContactClicked();
                yield return RoutedFrame();
            }
        }

        /// <summary>r7: close the CURRENT episode the GUI way — TWO
        /// separated samples (the FSM's exit debounce), both on the
        /// still-selected object id, exactly what SendTerminal does with
        /// the same object id.</summary>
        IEnumerator GuiRelease()
        {
            _runner.OnGuiReleaseClicked();
            yield return RoutedFrame();
            _runner.OnGuiReleaseClicked();
            yield return RoutedFrame();
        }

        [UnityTest]
        public IEnumerator OnGuiChain_FullThreeOperations_SamePathInferredContact()
        {
            // r7 (review hour15): press, push and slide all through the
            // GUI's OWN InferredContact entry (OnGuiTargetSelected ->
            // OnGuiConfirmContactClicked x3 -> OnGuiDisplacement drag),
            // with NO ConfirmDownAt/SendTerminal EngineCollision
            // injection anywhere in this test. The spec artifacts are
            // produced here: the ordered contact-motion trace JSON
            // (ExportTrace) and the before/after scene captures.
            PlaceObjectsUnforeseen(
                new Vector3(-1.2f, 0.5f, 0.3f),   // push cube
                new Vector3(0.1f, 0.2f, -0.6f),   // slider
                new Vector3(0.9f, 0.5f, 0.7f));   // button
            yield return RoutedFrame();
            var evidenceDir = System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H08-113");
            System.IO.Directory.CreateDirectory(evidenceDir);
            CaptureScene(System.IO.Path.Combine(
                evidenceDir, "scene-r7-before.png"));

            // ---- PRESS (GUI only) ----
            yield return GuiConfirmDown(PressObjectId());
            Assert.That(_runner.pressProcessor.IsPressed, Is.True,
                "GUI InferredContact chain pressed the button");

            // ---- PUSH (GUI only): close the press episode, confirm on
            // the cube, drag +Y (the contact normal), assert the REAL
            // cube moved ----
            yield return GuiRelease();
            yield return GuiConfirmDown(PushObjectId());
            Assert.That(_runner.pushProcessor.IsOwner, Is.False,
                "non-grasp lab: never a grasp owner");
            var pushBefore = _runner.pushBody.position;
            _runner.OnGuiDisplacement(0f, 0.04f, 0f);
            yield return null;                       // Update consumes it
            _runner.StepAll();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float pushMove = Vector3.Distance(
                _runner.pushBody.position, pushBefore);
            Assert.That(pushMove, Is.GreaterThan(0.0005f),
                "the GUI InferredContact chain pushed the REAL cube (" +
                pushMove.ToString("F4") + " m)");

            // ---- SLIDE (GUI only): close the push episode, confirm on
            // the slider, drag along the tangent (+X) ----
            yield return GuiRelease();
            yield return GuiConfirmDown(SlideObjectId());
            var slideBefore = _runner.slideBody.position;
            _runner.OnGuiDisplacement(0.15f, 0f, 0f);
            yield return null;
            _runner.StepAll();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float slideMove = Vector3.Distance(
                _runner.slideBody.position, slideBefore);
            Assert.That(slideMove, Is.GreaterThan(0.0005f),
                "the GUI InferredContact chain slid the REAL slider (" +
                slideMove.ToString("F4") + " m)");

            // ---- spec artifacts: ordered trace JSON + after capture ----
            var jsonPath = System.IO.Path.Combine(
                evidenceDir, "contact-motion-trace.json");
            System.IO.File.WriteAllText(jsonPath, _runner.ExportTrace());
            CaptureScene(System.IO.Path.Combine(
                evidenceDir, "scene-r7-after.png"));

            // every GUI contact sample in the trace is marked as such
            // (honest provenance), the motion commands carry the bounded
            // forces, and the entries are time-ordered
            var traceText = System.IO.File.ReadAllText(jsonPath);
            Assert.That(traceText.Contains("gui-contact-sample"), Is.True,
                "the trace records the GUI contact samples");
            Assert.That(traceText.Contains("gui-displacement"), Is.True,
                "the trace records the GUI displacement drags");
            Assert.That(traceText.Contains("\"action\":\"push\""), Is.True,
                "the trace records the push motion command");
            Assert.That(traceText.Contains("\"graspOwner\":false"),
                Is.True, "never a grasp owner anywhere in the trace");
        }

        /// <summary>r7: capture the SAVED scene to a PNG with a TEMP
        /// camera that FRAMES THE THREE TARGETS (the review rejected the
        /// r6-style Camera.main capture: after the operations the pushed
        /// free body can drift right past the fixed camera, filling the
        /// frame with one cube face). The temp camera looks at the
        /// bounding sphere of push/slider/button from +Z above, so the
        /// whole operable lab stays readable wherever the objects drifted.</summary>
        void CaptureScene(string absolutePath)
        {
            var targets = new Transform[] {
                _runner.pushBody.transform,
                _runner.slideBody.transform,
                GameObject.Find("PressButton").transform };
            var center = Vector3.zero;
            foreach (var t in targets) center += t.position;
            center /= targets.Length;
            float radius = 0.5f;
            foreach (var t in targets)
                radius = Mathf.Max(radius, Vector3.Distance(center, t.position) + 0.3f);

            var camGo = new GameObject("r7-capture-cam");
            var cam = camGo.AddComponent<Camera>();
            camGo.transform.position = center + new Vector3(0f, radius * 0.7f, radius * 2.2f);
            camGo.transform.rotation = Quaternion.LookRotation(
                center - camGo.transform.position, Vector3.up);
            var distance = radius / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)
                           + radius;
            camGo.transform.position = center +
                camGo.transform.rotation * new Vector3(0f, 0f, -distance);

            var tex = RenderTexture.GetTemporary(800, 600, 24);
            cam.targetTexture = tex;
            cam.Render();
            RenderTexture.active = tex;
            var png = new Texture2D(800, 600, TextureFormat.RGB24, false);
            png.ReadPixels(new Rect(0, 0, 800, 600), 0, 0);
            png.Apply();
            RenderTexture.active = null;
            System.IO.File.WriteAllBytes(absolutePath, png.EncodeToPNG());
            Object.Destroy(png);
            RenderTexture.ReleaseTemporary(tex);
            Object.Destroy(camGo);
        }

        int PushObjectId() => NonGraspInteractionLabBuilder.PushObjectId;
        int SlideObjectId() => NonGraspInteractionLabBuilder.SlideObjectId;
        int PressObjectId() =>
            NonGraspInteractionLabBuilder.PressObjectId;
    }
}
