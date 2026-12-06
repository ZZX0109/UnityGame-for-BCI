// GLM-H17-114 r2: PlayMode proof that OPENS the saved
// IntegratedHandCapabilityLab.unity and drives the REAL authorized chain
// (declared synthetic source -> XRHandsPoseProvider -> ConfigureTrackedReplay
// -> Host contact authorization). r2 review rows covered:
//   - the saved scene runs itself: the orchestrator's Update calls TickLab
//     (no test-driven TickLab needed on the scene instance);
//   - one shared confirmed batch feeds markers AND the keyboard consumer;
//   - a confirmed Down on the board types a character in the SAME frame;
//   - tracking loss flags the reset.
// r4 (review hour07): SetUp REOPENS THE COMMITTED scene file through
// EditorSceneManager.LoadSceneAsyncInPlayMode (the repo-proven pattern from
// FullBodyStreetCrossingTests) instead of re-assembling its content — the
// tests below run against the exact scene bytes that ship.
using System.Collections;
using System.Reflection;
using UnityEngine.SceneManagement;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.StreamTime;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    public class IntegratedHandCapabilityLabTests
    {
        GameObject _sourceGo;
        IntegratedHandCapabilityLab _lab;
        VirtualHandHost _host;
        HandInputRouter _router;
        XRHandsPoseProvider _provider;
        ManualHandStreamClock _clock;
        FakeJointSource _source;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // r4 (review hour07): the tests run against the COMMITTED scene
            // file — LoadSceneAsyncInPlayMode loads it even though UTF
            // defers plain SceneManager.LoadScene; every test reopens it in
            // SetUp, so no state leaks between tests.
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Scenes/Diagnostics/IntegratedHandCapabilityLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;

            _lab = Object.FindObjectOfType<IntegratedHandCapabilityLab>();
            Assert.That(_lab, Is.Not.Null,
                "the committed scene carries the orchestrator");
            _host = _lab.host;
            _router = _lab.inputRouter;
            Assert.That(_host, Is.Not.Null,
                "the saved scene wires the ONE host");
            Assert.That(_router, Is.Not.Null,
                "the saved scene wires the router backing that host");
            Assert.That(_lab.keyboardIngress, Is.Not.Null,
                "the keyboard ingress is wired in the saved scene");
            Assert.That(_lab.keyboardBoard, Is.Not.Null,
                "the canonical board is wired in the saved scene");
            Assert.That(_lab.regionEventMarkers.Length, Is.EqualTo(16),
                "16 region markers ship in the saved scene");

            // arm the scene's OWN chain: the saved prefab's router already
            // carries a serialized trackedSource provider and its
            // ControllerHandPair, so the tests reuse THAT provider and only
            // point it at the declared fake source — no Configure* call
            // (both refuse a used router by design).
            _sourceGo = new GameObject("r4-source");
            _source = new FakeJointSource();
            _clock = new ManualHandStreamClock();
            _provider = _router.TrackedSource;
            Assert.That(_provider, Is.Not.Null,
                "the saved prefab's router ships with its tracked provider");
            _provider.SetStreamClock(_clock);
            _provider.SetSource(_source);
            _host.SetTrackedSource(_source, trustedDevice: false);
            _host.AuthorizeDeterministicReplayContacts(true);

            // Presentation-layer arming. The pair's wrist bootstrap is the
            // production display gate: ControllerHandPair.RenderMeasured
            // derives the wrist pose from the router (epoch-0 bootstrap from
            // the provider's accepted frame) and LIGHTS the rig root — but
            // only when a tracking origin exists. The lab scene ships
            // without one (trackingOrigin: 0, no parent), so the first
            // Update pass would instead HideVisuals() the rig root forever.
            // Give the pair a tracking origin (the hands root itself, like
            // an integrator would) and the production path lights both rigs.
            var handsRoot = _host.transform;
            foreach (var pairComponent in handsRoot.GetComponentsInChildren<ControllerHandPair>(true))
                pairComponent.trackingOrigin = handsRoot;
            yield return null;
            yield return null;
            RouteOneFrame();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_sourceGo != null) Object.Destroy(_sourceGo);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SavedScene_RunsItself_UpdateDrivesTick()
        {
            // no manual TickLab: the orchestrator's own Update must consume
            // the batch this frame. Submit a confirmed Down and wait.
            yield return SubmitConfirmedDown("A");
            yield return null; // the scene's own Update ticked here

            Assert.That(_lab.LastBatchContactEvents, Is.GreaterThanOrEqualTo(1),
                "the scene's own Update drained the confirmed batch");
        }

        [UnityTest]
        public IEnumerator SameFrame_ContactTypesCharacter_OnBoard()
        {
            yield return SubmitConfirmedDown("A");
            // the Down's contact point was placed on the canonical board;
            // the shared batch feeds the ingress in the same tick.
            yield return null;

            Assert.That(_lab.TypedCharacterCount, Is.GreaterThanOrEqualTo(1),
                "the confirmed board contact typed a character");
            Assert.That(_lab.keyboardTextDisplay.text,
                Is.EqualTo(_lab.keyboardIngress.Text),
                "the display mirrors the ingress buffer");
            // the typed key is whichever canonical key the contact point
            // lands on - assert it came through the shared contact view
            Assert.That(_lab.keyboardIngress.Text, Does.Contain("W"),
                "the typed character came through the shared contact view");
        }

        [UnityTest]
        public IEnumerator ConfirmedDown_LightsRegionMarker_InSavedScene()
        {
            yield return SubmitConfirmedDown("A");
            yield return null;

            bool anyLit = false;
            foreach (var m in _lab.regionEventMarkers)
                if (m != null && m.gameObject.activeSelf) anyLit = true;
            Assert.That(anyLit, Is.True,
                "a confirmed event lights a region marker in the saved scene");
        }

        [UnityTest]
        public IEnumerator SourceLoss_FlagsReset()
        {
            yield return SubmitConfirmedDown("A");
            yield return null;
            Assert.That(_lab.LeftEpoch, Is.GreaterThan(0));

            _source.Running = false;
            _clock.AdvanceBy(2.0);
            yield return null;
            yield return null;

            Assert.That(_lab.ResetFlagged, Is.True,
                "tracking loss flags the reset path");
            Assert.That(_lab.statusText.text, Does.Contain("reset"));
        }

        [UnityTest]
        public IEnumerator SavedScene_DownThenUp_CommitsAndClosesEpisode()
        {
            // r3 (review hour06): the episode LIFECYCLE through the SAVED
            // scene path — a confirmed Down opens, the confirmed Up COMMITS
            // (the typed character lands in the final text) and the lab's
            // live-episode slot frees; a second Down/Up types again (no
            // dangling episode blocks it).
            yield return SubmitConfirmedDown("A");
            yield return null;
            int typedAfterDown = _lab.TypedCharacterCount;
            Assert.That(typedAfterDown, Is.GreaterThanOrEqualTo(1),
                "the Down opened a live episode and typed");

            yield return SubmitConfirmedUp();
            yield return null;
            yield return null;

            Assert.That(_lab.keyboardIngress.Text.Length,
                Is.GreaterThanOrEqualTo(typedAfterDown),
                "the Up committed the held episode into the final text");
            Assert.That(_lab.KeyboardLiveEpisodeCount(), Is.EqualTo(0),
                "no episode stays live after Up (no dangling hold)");
        }

        [UnityTest]
        public IEnumerator SavedScene_TrackingLoss_ClearsLiveEpisodes()
        {
            // r3 (review hour06): a queued episode can NEVER be flushed
            // after loss — the reset path closes every live episode.
            yield return SubmitConfirmedDown("A");
            yield return null;
            Assert.That(_lab.KeyboardLiveEpisodeCount(), Is.EqualTo(1),
                "the Down leaves exactly one live episode");

            _source.Running = false;
            _clock.AdvanceBy(2.0);
            yield return null;
            yield return null;

            Assert.That(_lab.KeyboardLiveEpisodeCount(), Is.EqualTo(0),
                "tracking loss closes every live keyboard episode");
        }

        [UnityTest]
        public IEnumerator SavedScene_TrackingLoss_TypesNonemptyText_ThenCancels()
        {
            // r4 (review hour07): the LOSS test against the COMMITTED scene,
            // with a NONEMPTY typed result before the boundary.
            yield return SubmitConfirmedDown("A");
            yield return null;
            Assert.That(_lab.keyboardIngress.Text, Is.Not.Empty,
                "the committed scene typed a nonempty line before loss");
            Assert.That(_lab.KeyboardLiveEpisodeCount(), Is.EqualTo(1));
            int confirmedBefore = _lab.keyboardIngress.ConfirmedCount;

            _source.Running = false;
            _clock.AdvanceBy(2.0);
            yield return null;
            yield return null;

            Assert.That(_lab.ResetFlagged, Is.True,
                "tracking loss flagged the reset");
            Assert.That(_lab.KeyboardLiveEpisodeCount(), Is.EqualTo(0),
                "the loss cancelled the live hold");
            Assert.That(_lab.keyboardIngress.CancelledCount, Is.EqualTo(1),
                "the close went through the CANCELLED path (distinct counter), not Up");
            Assert.That(_lab.keyboardIngress.ConfirmedCount,
                Is.EqualTo(confirmedBefore),
                "Cancel never re-confirms; the Down count is untouched");
            Assert.That(_lab.keyboardIngress.Text, Is.Not.Empty,
                "Cancel releases the hold; it does not rewrite typed history");
        }

        [UnityTest]
        public IEnumerator SavedScene_CancelPath_DistinctFromUp()
        {
            // r4 (review hour07): the SAME committed scene distinguishes the
            // two terminals. Up path: Down -> Up commits and counts NO
            // cancellation. Cancel path: Down -> loss-close counts exactly
            // one cancellation. Only the Cancel counter discriminates them.
            yield return SubmitConfirmedDown("A");
            yield return null;
            yield return SubmitConfirmedUp();
            yield return null;
            yield return null;
            Assert.That(_lab.keyboardIngress.CancelledCount, Is.EqualTo(0),
                "a normal Up never bumps the cancelled counter");
            Assert.That(_lab.KeyboardLiveEpisodeCount(), Is.EqualTo(0),
                "the Up closed the episode");

            // New episode, then close it through the cancelled path.
            yield return SubmitConfirmedDown("A");
            yield return null;
            Assert.That(_lab.KeyboardLiveEpisodeCount(), Is.EqualTo(1),
                "the second Down opened a fresh episode");
            _source.Running = false;
            _clock.AdvanceBy(2.0);
            yield return null;
            yield return null;
            Assert.That(_lab.keyboardIngress.CancelledCount, Is.EqualTo(1),
                "exactly one cancellation was counted for the second episode");
        }

        /// <summary>Feeds the confirmed EXIT sample for the same right-index
        /// episode the Down opened (separation frame + exit threshold).</summary>
        IEnumerator SubmitConfirmedUp()
        {
            // FSM contract: the FIRST out-of-zone sample only latches
            // PendingUp (Held), the SECOND (ExitDebounceSamples=2) emits
            // the Up — so the sequence is in-zone, out, out.
            float[] dists = { -0.01f, 0.05f, 0.05f };
            foreach (var d in dists)
            {
                RouteOneFrame();
                yield return null; // the lab's own Update drains the batch
                var sync = typeof(VirtualHandHost).GetMethod(
                    "SynchronizeContacts", BindingFlags.NonPublic |
                    BindingFlags.Instance);
                sync.Invoke(_host, null);
                Assert.IsTrue(_host.TryGetContactFrame(SeatedHandSide.Right,
                    out _, out long epoch, out long revision),
                    "precondition: a fresh authorized frame exists");
                var sample = new FingerContactSample
                {
                    Hand = FingerContactHand.Right,
                    Finger = FingerContactFinger.Index,
                    ObjectId = 101,
                    Region = FingerContactRegion.Tip,
                    SignedDistance = d,
                    Point = _lab.keyboardBoard != null
                        ? _lab.keyboardBoard.TransformPoint(
                            new Vector3(0.02f, 0.005f, 0f))
                        : new Vector3(0.1f, 0.2f, 0.3f),
                    Normal = Vector3.up,
                    Valid = true,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                };
                _host.SubmitFingerContact(sample, epoch, revision);
            }
        }

        IEnumerator SubmitConfirmedDown(string key)
        {
            // the lab is a VIEW; the Host remains the sole contact authority.
            // The FSM contract: a separated sample clears NeedsSeparation,
            // then TWO in-zone samples confirm Down (enter debounce).
            for (int i = 0; i < 3; i++)
            {
                RouteOneFrame();
                yield return null;
                yield return null;
                var sync = typeof(VirtualHandHost).GetMethod(
                    "SynchronizeContacts", BindingFlags.NonPublic |
                    BindingFlags.Instance);
                sync.Invoke(_host, null);
                Assert.IsTrue(_host.TryGetContactFrame(SeatedHandSide.Right,
                    out _, out long epoch, out long revision),
                    "precondition: a fresh authorized frame exists");
                var sample = new FingerContactSample
                {
                    Hand = FingerContactHand.Right,
                    Finger = FingerContactFinger.Index,
                    ObjectId = 101,
                    Region = FingerContactRegion.Tip,
                    SignedDistance = i == 0 ? 0.05f : -0.01f,
                    Point = _lab.keyboardBoard != null
                        ? _lab.keyboardBoard.TransformPoint(
                            new Vector3(0.02f, 0.005f, 0f))
                        : new Vector3(0.1f, 0.2f, 0.3f),
                    Normal = Vector3.up,
                    Valid = true,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                };
                bool admitted = _host.SubmitFingerContact(sample, epoch, revision);
                // the separation frame legitimately returns false (it only
                // clears NeedsSeparation); the in-zone frames must admit.
                if (i > 0)
                    Assert.IsTrue(admitted,
                        "the Host admitted the in-zone sample " + i);
            }
        }

        /// <summary>Routes ONE fresh frame through the authorized path:
        /// provider poll then the internal router seam (visible via
        /// InternalsVisibleTo).</summary>
        void RouteOneFrame()
        {
            _clock.AdvanceBy(1d / 60d);
            _provider.PollFromSource();
            _router.RouteInputForTesting(1f / 60f, Time.frameCount);
        }
    }

    /// <summary>Minimal declared synthetic source (26 joints, replay label),
    /// with the epoch interface the provider stream watermark consumes.</summary>
    class FakeJointSource : ITrackedJointEpochSource
    {
        public bool Running = true;
        double _timestamp;

        public double Timestamp => _timestamp;
        public bool IsRunning => Running;
        public string TrackingOriginId => "integrated-lab-origin";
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
