using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// GLM-H12-101 (rework 10): real PlayMode lifecycle proof for the
    /// keyboard contact path — the authority link grants from the tracked
    /// source lifecycle (never a caller-set bool), the bridge probes the
    /// canonical seam through Update, and epoch-matched revocation
    /// terminates open episodes at the ingress. The fake source here
    /// provides MEASURED-STYLE positioned tips; no live device is claimed.
    /// </summary>
    public sealed class KeyboardAuthorityPlayModeTests
    {
        private readonly System.Collections.Generic.List<Object> _created =
            new System.Collections.Generic.List<Object>();

        private GameObject _root;
        private KeyboardContactIngress _ingress;
        private KeyboardContactBridge _bridge;
        private KeyboardHostAuthorityLink _link;
        private FakeSource _source;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _root = new GameObject("KeyboardAuthorityRoot");
            _created.Add(_root);
            _ingress = _root.AddComponent<KeyboardContactIngress>();
            _bridge = _root.AddComponent<KeyboardContactBridge>();
            _link = _root.AddComponent<KeyboardHostAuthorityLink>();
            _source = new FakeSource();
            _link.BindSource(_source, SeatedHandSide.Left);
            yield return null;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _created)
                if (o != null) Object.Destroy(o);
            _created.Clear();
        }

        [UnityTest]
        public IEnumerator Update_GrantsOnTracking_ReleasesOnLoss_ByEpoch()
        {
            Assert.IsFalse(_bridge.IsHostAuthorized, "starts closed");

            // Frame 1: the source starts tracking — the link grants epoch 1.
            var keyF = KeyboardLab.KeyCenterMeters('F');
            _source.SetTip(TrackedJoint.IndexTip, new Vector3(keyF.x, keyF.y, 0f));
            yield return null; // one real Update tick
            Assert.IsTrue(_bridge.IsHostAuthorized, "tracked source grants trust");
            Assert.AreEqual(1, _link.CurrentEpoch);

            // The tip presses F: the bridge's own Update opens the episode.
            yield return null;
            Assert.IsTrue(_ingress.IsHeld(KeyboardLab.Finger.LeftIndex),
                "authorized probe opens a real episode at the ingress");
            Assert.AreEqual(1, _ingress.ConfirmedCount);

            // Tracking lost: epoch-matched revocation releases the episode.
            _source.SetAllInvalid();
            yield return null;
            Assert.IsFalse(_bridge.IsHostAuthorized, "loss revokes trust");
            Assert.IsFalse(_ingress.IsHeld(KeyboardLab.Finger.LeftIndex),
                "the open episode terminates at the ingress on loss");

            // Recovery opens a NEW epoch (the stale one cannot re-grant).
            _source.SetTip(TrackedJoint.IndexTip, new Vector3(keyF.x, keyF.y, 0f));
            yield return null;
            Assert.AreEqual(2, _link.CurrentEpoch, "recovery opens a new epoch");
            Assert.IsTrue(_bridge.IsHostAuthorized);
        }

        [UnityTest]
        public IEnumerator UnauthorizedBridge_NeverTypes()
        {
            // The source stays silent: no grant, no probing, no text.
            yield return null;
            yield return null;
            Assert.IsFalse(_bridge.IsHostAuthorized);
            Assert.AreEqual(0, _ingress.ConfirmedCount);
            Assert.AreEqual(string.Empty, _ingress.Text);
        }

        private sealed class FakeSource : ITrackedJointSource
        {
            private readonly TrackedJointSample[] _samples =
                new TrackedJointSample[TrackedJointSourceSeam.JointCount];

            public double Timestamp => 1.0;
            public long ProducerEpoch => 1;
            private ulong _pseq;
            public ulong ProducerSequence => ++_pseq;
            public bool IsRunning => true;
            public string TrackingOriginId => "playtest-origin";
            public string InputSource => "synthetic-playtest";

            public void SetTip(TrackedJoint joint, Vector3 boardLocalPoint)
            {
                _samples[(int)joint - 1] = new TrackedJointSample
                {
                    JointId = (int)joint,
                    Pose = new Pose(boardLocalPoint, Quaternion.identity),
                    IsValid = true,
                };
            }

            public void SetAllInvalid()
            {
                for (int i = 0; i < _samples.Length; i++)
                {
                    _samples[i] = new TrackedJointSample
                    {
                        JointId = i + 1,
                        Pose = Pose.identity,
                        IsValid = false,
                    };
                }
            }

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                samples = _samples;
                return true;
            }
        }
    }
}
