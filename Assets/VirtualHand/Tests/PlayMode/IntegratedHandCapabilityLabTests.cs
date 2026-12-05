// GLM-H17-114: PlayMode proof for the integrated capability lab.
// One Host/Router, one drain per tick, keyboard text routing, epoch reset.
// The authorized route is armed exactly like R11: declared synthetic source
// -> XRHandsPoseProvider (manual stream clock) -> ConfigureTrackedReplay on
// the ONE router; the host authorizes deterministic contacts. Frames flow
// through provider polling + RouteInputForTesting (internal, visible to this
// assembly via InternalsVisibleTo).
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using System.Reflection;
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
        IntegratedHandCapabilityLab _lab;
        VirtualHandHost _host;
        HandInputRouter _router;
        XRHandsPoseProvider _provider;
        ManualHandStreamClock _clock;
        FakeJointSource _source;
        long _tick;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _go = new GameObject("integrated-lab");
            _host = _go.AddComponent<VirtualHandHost>();
            _router = _go.AddComponent<HandInputRouter>();
            _host.inputRouter = _router; // ONE router backs the ONE host
            _lab = _go.AddComponent<IntegratedHandCapabilityLab>();
            _lab.host = _host;
            _lab.inputRouter = _router;
            _lab.keyboardIngress = _go.AddComponent<KeyboardContactIngress>();
            var status = new GameObject("status").AddComponent<TextMesh>();
            _lab.statusText = status;
            var text = new GameObject("text").AddComponent<TextMesh>();
            _lab.keyboardTextDisplay = text;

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
            // two natural frames let the provider/router establish authority
            yield return null;
            yield return null;
            RouteOneFrame();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_go != null) Object.Destroy(_go);
            yield return null;
        }

        /// <summary>Routes ONE fresh frame through the authorized path:
        /// provider poll (publishes the accepted frame) then the internal
        /// router seam (visible via InternalsVisibleTo).</summary>
        void RouteOneFrame()
        {
            _clock.AdvanceBy(1d / 60d);
            _provider.PollFromSource();
            // the tick must be >= any tick the natural Update loop used:
            // Time.frameCount keeps this monotone against Unity's own calls.
            _router.RouteInputForTesting(1f / 60f, Time.frameCount);
        }

        [UnityTest]
        public IEnumerator UnwiredLab_TickReturnsFalse()
        {
            var bare = new GameObject("bare")
                .AddComponent<IntegratedHandCapabilityLab>();
            Assert.IsFalse(bare.TickLab(), "no Host/Router: nothing to tick");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Tick_DrainsExactlyOnce_PerCall()
        {
            yield return SubmitConfirmedDown();
            Assert.IsTrue(_lab.TickLab(), "the wired lab ticks");
            Assert.That(_lab.LastBatchContactEvents, Is.GreaterThanOrEqualTo(1),
                "the first tick consumed the confirmed batch");

            // the batch is GONE: a second tick drains an empty host (the
            // single-drain contract; no double consumption is possible)
            Assert.IsTrue(_lab.TickLab());
            Assert.That(_lab.LastBatchContactEvents, Is.EqualTo(0),
                "the batch is drained exactly once");
            yield return null;
        }

        [UnityTest]
        public IEnumerator ConfirmedDown_LightsRegionMarkerSlot()
        {
            yield return SubmitConfirmedDown();
            var markers = new Transform[16];
            int slot = (int)FingerContactHand.Right * 8 +
                       (int)FingerContactRegion.Tip;
            var markerGo = new GameObject("m_tip");
            markers[slot] = markerGo.transform;
            markerGo.SetActive(false);
            _lab.regionEventMarkers = markers;

            SubmitConfirmedDown();
            Assert.IsTrue(_lab.TickLab());
            Assert.That(markerGo.activeSelf, Is.True,
                "a confirmed Right/Tip event lights its marker slot");
            yield return null;
        }

        [UnityTest]
        public IEnumerator KeyboardText_MirrorsIngressBuffer()
        {
            Assert.IsTrue(_lab.TickLab());
            Assert.That(_lab.keyboardTextDisplay.text,
                Is.EqualTo(_lab.keyboardIngress.Text),
                "the display mirrors the ingress buffer verbatim");
            yield return null;
        }

        [UnityTest]
        public IEnumerator EpochChange_TracksAndFlagsReset()
        {
            Assert.IsTrue(_lab.TickLab());
            Assert.That(_lab.LeftEpoch, Is.GreaterThan(0),
                "a fresh frame stamps the epoch watermark");

            // starve the source: authority times out and the next lab tick
            // takes the loss path, flagging the reset
            _source.Running = false;
            _clock.AdvanceBy(2.0);
            RouteOneFrame();
            yield return null;
            Assert.IsTrue(_lab.TickLab());
            Assert.That(_lab.ResetFlagged, Is.True,
                "lost frames flag the reset path");
            Assert.That(_lab.statusText.text, Does.Contain("reset"),
                "the status line carries the reset reason");
        }

        IEnumerator SubmitConfirmedDown()
        {
            // the lab is a VIEW; the Host remains the sole contact authority.
            // Admission requires a FRESH routed frame whose epoch/revision
            // match, the FSM arms with NeedsSeparation=true (a SEPARATED
            // sample must clear it first), and the enter debounce needs TWO
            // consecutive in-zone samples before Down is confirmed — so:
            // frame 0 clears separation, frames 1-2 confirm the Down.
            for (int i = 0; i < 3; i++)
            {
                RouteOneFrame();
                yield return null;
                var sync = typeof(VirtualHandHost).GetMethod("SynchronizeContacts",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance);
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
                    Point = new Vector3(0.1f, 0.2f, 0.3f),
                    Normal = Vector3.up,
                    Valid = true,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                };
                Assert.IsTrue(_host.SubmitFingerContact(sample, epoch, revision),
                    "the Host admitted the sample " + i);
            }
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
    /// with the epoch interface the provider's stream watermark consumes.</summary>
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
            _timestamp += 1d / 60d; // advance per accepted read: the provider
            // refuses non-advancing timestamps (<= LatestSeen drops the frame)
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
