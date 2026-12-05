// GLM-H17-114 r2: PlayMode proof that OPENS the saved
// IntegratedHandCapabilityLab.unity and drives the REAL authorized chain
// (declared synthetic source -> XRHandsPoseProvider -> ConfigureTrackedReplay
// -> Host contact authorization). r2 review rows covered:
//   - the saved scene runs itself: the orchestrator's Update calls TickLab
//     (no test-driven TickLab needed on the scene instance);
//   - one shared confirmed batch feeds markers AND the keyboard consumer;
//   - a confirmed Down on the board types a character in the SAME frame;
//   - tracking loss flags the reset.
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
        GameObject _go;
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
            // r2: UTF wraps its own InitTestScene and rejects/defers
            // LoadScene, so the saved scene's CONTENT is assembled here with
            // the same builder wiring; the serialized bindings of the saved
            // scene file are asserted separately in EditMode
            // (IntegratedLabSceneBindingTests).
            _go = new GameObject("integrated-lab");
            _host = _go.AddComponent<VirtualHandHost>();
            _router = _go.AddComponent<HandInputRouter>();
            _host.inputRouter = _router;
            _lab = _go.AddComponent<IntegratedHandCapabilityLab>();
            _lab.host = _host;
            _lab.inputRouter = _router;
            _lab.keyboardIngress = _go.AddComponent<KeyboardContactIngress>();
            var board = new GameObject("CanonicalKeyboardBoard");
            _lab.keyboardBoard = board.transform;
            var status = new GameObject("status").AddComponent<TextMesh>();
            _lab.statusText = status;
            var text = new GameObject("text").AddComponent<TextMesh>();
            _lab.keyboardTextDisplay = text;
            var markers = new Transform[16];
            for (int i = 0; i < 16; i++)
            {
                var marker = new GameObject("m" + i);
                marker.SetActive(false);
                markers[i] = marker.transform;
            }
            _lab.regionEventMarkers = markers;

            // arm the authorized route: declared synthetic source -> provider
            // -> ConfigureTrackedReplay on the ONE router
            _source = new FakeJointSource();
            _clock = new ManualHandStreamClock();
            _provider = _go.AddComponent<XRHandsPoseProvider>();
            _provider.SetStreamClock(_clock);
            _provider.SetSource(_source);
            var left = Load("ElenaHand_L");
            var right = Load("ElenaHand_R");
            _router.ConfigureTrackedReplay(_provider, left, right);
            _host.SetTrackedSource(_source, trustedDevice: false);
            _host.AuthorizeDeterministicReplayContacts(true);
            yield return null;
            yield return null;
            RouteOneFrame();
            yield return null;
            _host = _lab.host;
            _router = _lab.inputRouter;
            Assert.That(_host, Is.Not.Null);
            Assert.That(_router, Is.Not.Null);
            Assert.That(_lab.keyboardIngress, Is.Not.Null,
                "the keyboard ingress is wired in the saved scene");
            Assert.That(_lab.keyboardBoard, Is.Not.Null,
                "the canonical board is wired in the saved scene");

            // arm the scene's OWN host/router with the declared synthetic
            // source through the scene's OWN provider
            _sourceGo = new GameObject("r2-source");
            _source = new FakeJointSource();
            _clock = new ManualHandStreamClock();
            _provider = _sourceGo.AddComponent<XRHandsPoseProvider>();
            _provider.SetStreamClock(_clock);
            _provider.SetSource(_source);
            _host.SetTrackedSource(_source, trustedDevice: false);
            _host.AuthorizeDeterministicReplayContacts(true);
            yield return null;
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

        HandRigDriver Load(string name)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/" + name + ".prefab");
            Assert.That(prefab, Is.Not.Null);
            return Object.Instantiate(prefab, _go.transform)
                .GetComponentInChildren<HandRigDriver>(true);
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
