using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand.Tracking;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-101 (rework 7): scene-wiring roundtrip. The VirtualKeyboardLab
    /// scene must reference KeyboardContactIngress, KeyboardContactBridge
    /// and KeyboardBoardMeshBuilder by serialized GUID (no orphaned
    /// scripts); the visible contact path must go through the trusted
    /// router edges (bridge), and the board must have rendered geometry.
    /// The scripted KeyboardLabSceneDriver stays out of the scene (test-only).
    /// </summary>
    public class KeyboardLabSceneWiringTests
    {
        private const string ScenePath = "Assets/VirtualHand/Scenes/VirtualKeyboardLab.unity";

        /// <summary>r10: per-test epoch source for GrantHostAuthority calls.</summary>
        private long s_epoch;

        [Test]
        public void R7_Scene_ReferencesIngressBridgeMesh_NoOrphanGuids()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Assert.IsTrue(scene.IsValid(), "scene must load");

            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            var meshes = UnityEngine.Object.FindObjectOfType<KeyboardBoardMeshBuilder>();
            Assert.IsNotNull(ingress, "KeyboardContactIngress must be present in the scene");
            Assert.IsNotNull(bridge, "KeyboardContactBridge must be present in the scene");
            Assert.IsNotNull(meshes, "KeyboardBoardMeshBuilder must be present in the scene");
            Assert.IsNull(UnityEngine.Object.FindObjectOfType<KeyboardLabSceneDriver>(),
                "the scripted test-only driver must NOT be part of the scene contact path");

            // Serialized wiring: bridge.ingress is a real reference, not the
            // null a GUID orphan produces.
            Assert.IsNotNull(bridge.ingress, "bridge.ingress must be wired");
            Assert.AreSame(bridge.ingress, ingress, "bridge.ingress must reference THE ingress");
        }

        [Test]
        public void R8_Bridge_ConsumesPerJointFramesDeterministically()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            Assert.IsTrue(scene.IsValid() && bridge != null && ingress != null);

            // Deterministic fake source: F key position under the IndexTip,
            // every joint valid.
            var fake = new FakeJointSource();
            bridge.jointSource = fake;
            var keyF = KeyboardLab.KeyCenterMeters('F');
            fake.SetTip(TrackedJoint.IndexTip, transform: null, boardLocalPoint: new Vector3(keyF.x, keyF.y, 0f));

            ingress.ResetSession();
            Assert.IsTrue(bridge.GrantHostAuthority(++s_epoch), "epoch grant must succeed");
            bridge.ConsumeJointFrame();

            Assert.AreEqual(1, ingress.ConfirmedCount,
                "the IndexTip inside F's extent is a typed Down through the canonical seam");

            // Same frame again: episode is open, no duplicate Down.
            bridge.ConsumeJointFrame();
            ingress.Counters(out var confirmed, out var dup, out var missed, out var cancelled, out var staleUp);
            Assert.AreEqual(1, confirmed, "holding the tip inside the extent is idempotent");
            Assert.AreEqual(0, dup);

            // Tip lifts off the board: matching Up closes the episode.
            fake.ClearTip(TrackedJoint.IndexTip);
            bridge.ConsumeJointFrame();
            Assert.IsFalse(ingress.IsHeld(KeyboardLab.Finger.LeftIndex),
                "leaving the extent is the matching Up");
        }

        [Test]
        public void R8_Bridge_MapsEveryIntendedFingertipToItsOwnKey()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            Assert.IsTrue(scene.IsValid() && bridge != null && ingress != null);

            var fake = new FakeJointSource();
            bridge.jointSource = fake;
            // Five tips over five distinct keys: Q W E R T on the left hand's
            // five fingers in canonical finger order (thumb..little).
            var keys = new[] { 'Q', 'W', 'E', 'R', 'T' };
            var tipIds = new[] { TrackedJoint.ThumbTip, TrackedJoint.IndexTip,
                TrackedJoint.MiddleTip, TrackedJoint.RingTip, TrackedJoint.LittleTip };
            for (int i = 0; i < 5; i++)
            {
                var c = KeyboardLab.KeyCenterMeters(keys[i]);
                fake.SetTip(tipIds[i], null, new Vector3(c.x, c.y, 0f));
            }

            ingress.ResetSession();
            bridge.jointSource = fake;
            Assert.IsTrue(bridge.GrantHostAuthority(++s_epoch), "epoch grant must succeed");
            bridge.ConsumeJointFrame();

            ingress.Counters(out var confirmed, out var dup, out var missed, out var cancelled, out var staleUp);
            Assert.AreEqual(5, confirmed, "every intended fingertip maps to its own key Down");
            Assert.AreEqual(0, missed, "no per-joint misses on valid tips over key centers");
            Assert.AreEqual(" WERT", ingress.Text,
                "r9: the thumb tip types SPACE on its own channel; the four letter tips type WERT");
        }

        [Test]
        public void R8_Bridge_RefusesEverythingWhileHostUnauthorized()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            Assert.IsTrue(scene.IsValid() && bridge != null && ingress != null);

            var fake = new FakeJointSource();
            var keyF = KeyboardLab.KeyCenterMeters('F');
            fake.SetTip(TrackedJoint.IndexTip, null, new Vector3(keyF.x, keyF.y, 0f));

            ingress.ResetSession();
            bridge.RevokeHostAuthority(s_epoch); // Host trust gate closed
            bridge.ConsumeJointFrame();

            Assert.AreEqual(0, ingress.ConfirmedCount, "untrusted input produces no contacts");
            Assert.AreEqual(0, ingress.Text.Length, "untrusted input types nothing");
        }

        /// <summary>
        /// Deterministic fake joint source: 26-joint frame assembled from
        /// explicit per-joint poses; validity is per-joint.
        /// </summary>
        private class FakeJointSource : ITrackedJointSource
        {
            private readonly Dictionary<int, Pose> _poses = new Dictionary<int, Pose>();
            private readonly Dictionary<int, bool> _valid = new Dictionary<int, bool>();
            private double _ts = 1.0;
            public double Timestamp => _ts;
            public long ProducerEpoch => 1;
            private ulong _pseq = 1;
            public ulong ProducerSequence => _pseq; // advances ONLY with the clock
            public void AdvanceTimestamp() { _ts += 1.0; _pseq++; }
            public bool IsRunning => true;
            public string TrackingOriginId => "test-origin";
            public string InputSource => "synthetic-fake"; // never a device label

            public void SetTip(TrackedJoint joint, Transform transform, Vector3 boardLocalPoint)
            {
                _poses[(int)joint] = Pose.identity;
                _valid[(int)joint] = true;
                _boardPoints[(int)joint] = boardLocalPoint;
            }

            internal readonly Dictionary<int, Vector3> _boardPoints = new Dictionary<int, Vector3>();

            public void ClearTip(TrackedJoint joint)
            {
                _valid[(int)joint] = false;
            }

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                samples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
                for (int id = 1; id <= 26; id++)
                {
                    var pose = _poses.ContainsKey(id) ? _poses[id] : Pose.identity;
                    bool valid = _valid.ContainsKey(id) && _valid[id];
                    if (valid && _boardPoints.ContainsKey(id))
                        pose = new Pose(_boardPoints[id], Quaternion.identity);
                    samples[id - 1] = new TrackedJointSample
                    {
                        JointId = id,
                        Pose = pose,
                        IsValid = valid,
                    };
                }
                return true;
            }
        }

        [Test]
        public void R7_BoardHasRenderedKeyGeometry()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var meshes = UnityEngine.Object.FindObjectOfType<KeyboardBoardMeshBuilder>();
            Assert.IsTrue(scene.IsValid() && meshes != null);

            Assert.AreEqual(26, meshes.GeneratedKeyCount,
                "the frozen layout renders all 26 key cuboids");
            // The key positions come from the same canonical seam contract.
            var keysRoot = meshes.KeysRoot;
            var keyA = keysRoot.Find("Key_A");
            var keyQ = keysRoot.Find("Key_Q");
            Assert.IsNotNull(keyA, "Key_A rendered");
            Assert.IsNotNull(keyQ, "Key_Q rendered");
            var cA = KeyboardLab.KeyCenterMeters('A');
            var cQ = KeyboardLab.KeyCenterMeters('Q');
            Assert.AreEqual(cA.x, keyA.localPosition.x, 1e-6f);
            Assert.AreEqual(cA.y, keyA.localPosition.y, 1e-6f);
            Assert.AreEqual(cQ.x, keyQ.localPosition.x, 1e-6f);
        }

        [Test]
        public void R9_RevokedAuthority_TerminatesActiveEpisodes()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            Assert.IsTrue(scene.IsValid() && bridge != null && ingress != null);

            var fake = new FakeJointSource();
            bridge.jointSource = fake;
            var keyF = KeyboardLab.KeyCenterMeters('F');
            fake.SetTip(TrackedJoint.IndexTip, null, new Vector3(keyF.x, keyF.y, 0f));

            ingress.ResetSession();
            Assert.IsTrue(bridge.GrantHostAuthority(++s_epoch), "epoch grant must succeed");
            bridge.ConsumeJointFrame();
            Assert.AreEqual(1, ingress.ConfirmedCount, "episode opens under authority");

            // HOST AUTHORITY REVOKED: the open episode must terminate with
            // its matching Up immediately, and nothing new may be probed.
            bridge.RevokeAuthority();
            Assert.IsFalse(ingress.IsHeld(KeyboardLab.Finger.LeftIndex),
                "revocation terminates the active episode");

            ingress.Counters(out var confirmed, out var dup, out var missed, out var cancelled, out var staleUp);
            bridge.ConsumeJointFrame(); // gate closed: still nothing
            ingress.Counters(out confirmed, out dup, out missed, out cancelled, out staleUp);
            Assert.AreEqual(1, confirmed, "revoked authority admits nothing new");
        }

        [Test]
        public void R9_SidedFingerMapping_LeftAndRightNeverMix()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            Assert.IsTrue(scene.IsValid() && bridge != null && ingress != null);

            // The scene bridge is the LEFT side: IndexTip maps to LeftIndex.
            var fake = new FakeJointSource();
            bridge.jointSource = fake;
            var keyF = KeyboardLab.KeyCenterMeters('F');
            fake.SetTip(TrackedJoint.IndexTip, null, new Vector3(keyF.x, keyF.y, 0f));

            ingress.ResetSession();
            Assert.IsTrue(bridge.GrantHostAuthority(++s_epoch), "epoch grant must succeed");
            bridge.ConsumeJointFrame();

            Assert.IsTrue(ingress.IsHeld(KeyboardLab.Finger.LeftIndex),
                "the LEFT bridge maps IndexTip to LeftIndex (no cross-hand mixing)");
            Assert.IsFalse(ingress.IsHeld(KeyboardLab.Finger.RightIndex),
                "no RightIndex episode may appear from a left-side bridge");
        }

        // ---- r10 (hb-20261202-1517): epoch-gated authority + link wiring ----

        [Test]
        public void R10_StaleEpoch_CannotRevokeOrRegrant()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            Assert.IsTrue(scene.IsValid() && bridge != null);

            Assert.IsFalse(bridge.IsHostAuthorized, "starts unauthorized");
            Assert.IsFalse(bridge.GrantHostAuthority(0), "epoch 0 is never grantable");
            Assert.IsFalse(bridge.GrantHostAuthority(-5), "negative epoch refused");
            Assert.IsTrue(bridge.GrantHostAuthority(100), "first grant opens epoch 100");
            Assert.AreEqual(100, bridge.AuthorizedEpoch);

            Assert.IsFalse(bridge.GrantHostAuthority(50), "a STALE epoch cannot re-grant");
            Assert.AreEqual(100, bridge.AuthorizedEpoch, "authority stays with epoch 100");
            Assert.IsFalse(bridge.RevokeHostAuthority(50), "a stale epoch cannot revoke");
            Assert.IsTrue(bridge.IsHostAuthorized, "revocation by wrong epoch is a no-op");
            Assert.IsTrue(bridge.RevokeHostAuthority(100), "only the holding epoch revokes");
            Assert.IsFalse(bridge.IsHostAuthorized);
            Assert.IsFalse(bridge.RevokeHostAuthority(100), "revoked epoch cannot revoke twice");
        }

        [Test]
        public void R10_RevokeTerminatesOpenEpisodes_ThroughRealIngress()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            Assert.IsTrue(scene.IsValid() && bridge != null && ingress != null);

            var fake = new FakeJointSource();
            bridge.jointSource = fake;
            var keyF = KeyboardLab.KeyCenterMeters('F');
            fake.SetTip(TrackedJoint.IndexTip, null, new Vector3(keyF.x, keyF.y, 0f));

            ingress.ResetSession();
            Assert.IsTrue(bridge.GrantHostAuthority(++s_epoch));
            bridge.ConsumeJointFrame();
            Assert.IsTrue(ingress.IsHeld(KeyboardLab.Finger.LeftIndex), "F is held");

            // Epoch-matched revocation terminates the open episode: the
            // ingress live-state mirrors the revoked truth.
            Assert.IsTrue(bridge.RevokeHostAuthority(s_epoch));
            Assert.IsFalse(ingress.IsHeld(KeyboardLab.Finger.LeftIndex),
                "revocation must release the open episode at the ingress");
            bridge.ConsumeJointFrame();
            Assert.AreEqual(1, ingress.ConfirmedCount,
                "the closed gate probes nothing new (still the single pre-revoke Down)");
            Assert.IsFalse(ingress.IsHeld(KeyboardLab.Finger.LeftIndex),
                "and nothing reopens while trust is withdrawn");
        }

        [Test]
        public void R10_AuthorityLink_DrivesGrantRevokeByTrackingLifecycle()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            Assert.IsTrue(scene.IsValid() && bridge != null && ingress != null);

            // The scene already carries the serialized link (r10 wiring);
            // reuse it — a second AddComponent is illegal (DisallowMultiple).
            var link = UnityEngine.Object.FindObjectOfType<KeyboardHostAuthorityLink>();
            Assert.IsNotNull(link, "the scene must carry the authority link");
            var fake = new FakeJointSource();
            link.BindSource(fake, SeatedHandSide.Left);
            Assert.AreSame(fake, bridge.jointSource,
                "the link must inject the non-serializable source into the bridge");

            ingress.ResetSession();
            var keyF = KeyboardLab.KeyCenterMeters('F');
            fake.SetTip(TrackedJoint.IndexTip, null, new Vector3(keyF.x, keyF.y, 0f));

            // Tracking appears: the link grants a NEW epoch through the gate.
            link.DriveForTest(true);
            Assert.IsTrue(link.IsGranted && bridge.IsHostAuthorized);
            Assert.AreEqual(1, link.CurrentEpoch);

            // The bridge can now consume a real authorized frame end to end.
            bridge.ConsumeJointFrame();
            Assert.AreEqual(1, ingress.ConfirmedCount,
                "authorized ingress flow: source -> bridge -> canonical seam -> ingress");

            // Tracking lost: revocation BY EPOCH releases the episode.
            fake.ClearTip(TrackedJoint.IndexTip);
            link.DriveForTest(false);
            Assert.IsFalse(bridge.IsHostAuthorized, "loss revokes trust");
            Assert.IsFalse(ingress.IsHeld(KeyboardLab.Finger.LeftIndex),
                "the open episode terminated on tracking loss");

            // Recovery opens a NEW epoch; the stale one stays dead.
            // r12 contract: the SAME frame cannot re-arm (once-consumed).
            link.DriveForTest(true);
            Assert.IsFalse(bridge.IsHostAuthorized,
                "the stale frame cannot re-arm authority");
            fake.SetTip(TrackedJoint.IndexTip, null, new Vector3(keyF.x, keyF.y, 0f));
            fake.AdvanceTimestamp();   // a NEW frame arrives
            link.DriveForTest(true);
            Assert.AreEqual(2, link.CurrentEpoch, "recovery must open a new epoch");
            Assert.IsTrue(bridge.IsHostAuthorized);
            UnityEngine.Object.DestroyImmediate(link);
        }

        [Test]
        public void R10_LinkBindsSourceAndBridge_NoFileIdZero()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var link = UnityEngine.Object.FindObjectOfType<KeyboardHostAuthorityLink>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            var source = UnityEngine.Object.FindObjectOfType<TrackedJointFrameSource>();
            Assert.IsTrue(scene.IsValid() && link != null && bridge != null && source != null,
                "source, link and bridge all present in the scene");

            // Production binding: the link injects the source into the bridge
            // (no nonserialized fileID-0 hole).
            link.BindSource(source, SeatedHandSide.Left);
            Assert.AreSame(source, bridge.jointSource,
                "the link binds the scene source into the bridge");
        }

        [Test]
        public void R10_LinkEpochLifecycle_GrantRevokeRegrant()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            var link = UnityEngine.Object.FindObjectOfType<KeyboardHostAuthorityLink>();
            Assert.IsTrue(scene.IsValid() && link != null && bridge != null && ingress != null);

            // r12: the ticket clock comes from the bound source.
            var fake = new FakeJointSource();
            link.BindSource(fake, SeatedHandSide.Left);

            // No synthetic epoch: the link's lifecycle drives it.
            long epochBefore = link.CurrentEpoch;
            link.DriveForTest(true);  // tracking present -> grant (fresh epoch)
            Assert.IsTrue(bridge.IsHostAuthorized, "a tracked frame grants authority");
            Assert.GreaterOrEqual(link.CurrentEpoch, epochBefore);

            link.DriveForTest(false); // tracking lost -> revoke by epoch
            Assert.IsFalse(bridge.IsHostAuthorized, "loss revokes by epoch");

            // r12 contract: the SAME frame cannot re-arm — a recovery
            // needs a NEW frame (fresh ticket).
            link.DriveForTest(true);
            Assert.IsFalse(bridge.IsHostAuthorized,
                "the stale frame cannot re-arm authority (once-consumed)");

            fake.AdvanceTimestamp();   // a NEW frame arrives
            link.DriveForTest(true);  // recovery -> NEW epoch, re-granted
            Assert.IsTrue(bridge.IsHostAuthorized, "recovery re-grants under a new epoch");
            Assert.Greater(link.CurrentEpoch, epochBefore, "recovery opened a NEW epoch");
        }

        [Test]
        public void R10_LinkSamplesSourceOnce_FrameSequenceBound()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            var link = UnityEngine.Object.FindObjectOfType<KeyboardHostAuthorityLink>();
            Assert.IsTrue(scene.IsValid() && bridge != null && link != null);

            var fake = new FakeJointSource();
            link.BindSource(fake, SeatedHandSide.Left);
            var keyF = KeyboardLab.KeyCenterMeters('F');
            fake.SetTip(TrackedJoint.IndexTip, null, new Vector3(keyF.x, keyF.y, 0f));

            ingress.ResetSession();
            link.DriveForTest(true);
            bridge.ConsumeJointFrame(); // the link's single-sample hand-off
            Assert.AreEqual(1, ingress.ConfirmedCount,
                "the link's single sample feeds exactly one confirmed Down");
            Assert.Greater(bridge.LastFrameSequence, 0UL,
                "the authoritative frame sequence is bound at grant");
        }
        // ---- r12 (hb-20261202-1814): real producer, side/stop honesty, once-consumed host authority ----

        [Test]
        public void R12_Source_TimestampAdvances_SideHonesty_StopClears()
        {
            var go = new GameObject("src");
            var source = go.AddComponent<TrackedJointFrameSource>();
            Assert.IsFalse(source.IsRunning, "session opens only on the first Submit");

            var samples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
            for (int id = 1; id <= 26; id++)
                samples[id - 1] = new TrackedJointSample { JointId = id, Pose = Pose.identity, IsValid = true };

            source.Submit(samples, 1.0, SeatedHandSide.Left);
            Assert.AreEqual(1.0, source.Timestamp, "Timestamp advances with the submitted frame");
            Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Left, out _), "left served");
            Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                "a side with no submitted frame is NOT served (no cross-side bleed)");

            source.Submit(samples, 2.0, SeatedHandSide.Right);
            Assert.That(() => source.Submit(samples, 1.0, SeatedHandSide.Right),
                Throws.TypeOf<ArgumentException>(),
                "a non-advancing timestamp is refused — freshness by construction");
            source.Submit(samples, 3.0, SeatedHandSide.Right);
            Assert.AreEqual(3.0, source.Timestamp);
            Assert.IsTrue(source.TryGetJoints(SeatedHandSide.Right, out _), "right served after its own frame");

            source.Stop();
            Assert.IsFalse(source.IsRunning);
            Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Left, out _),
                "after Stop the SAME frame is not served again");
            Assert.IsFalse(source.TryGetJoints(SeatedHandSide.Right, out _),
                "after Stop NO side is served");

            UnityEngine.Object.DestroyImmediate(go);
        }

        [Test]
        public void R12_HostTicket_GrantedExactlyOnce_PerFramePerSide()
        {
            var hostGo = new GameObject("host");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, src);
            host.RegisterAuthoritySource(SeatedHandSide.Right, src);

            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 10.0, 1, 1, src),
                "the first presentation of a frame is granted");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 10.0, 1, 1, src),
                "the SAME frame identity is once-consumed — a replay cannot re-arm");
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Right, 10.0, 1, 1, src),
                "the other side is an independent identity");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Right, 10.0, 1, 1, src));
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 11.0, 1, 2, src),
                "a NEWER frame is a fresh ticket");
            // r13: an unnamed producer epoch or unstamped sequence grants nothing.
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 12.0, 0, 3, src),
                "epoch 0 grants nothing");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 12.0, 1, 0, src),
                "sequence 0 grants nothing");

            host.IsEnabled = false; // disabled host grants nothing
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 12.0, 1, 4, src),
                "a disabled host grants no authority");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void R12_Link_JoinsHostTicket_TrackedFrameAloneCannotGrant()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Assert.IsTrue(scene.IsValid());
            var link = UnityEngine.Object.FindObjectOfType<KeyboardHostAuthorityLink>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            var source = UnityEngine.Object.FindObjectOfType<TrackedJointFrameSource>();
            Assert.IsNotNull(link);

            var hostGo = new GameObject("host");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, src);
            host.RegisterAuthoritySource(SeatedHandSide.Right, src);
            link.host = host;
            link.BindSource(source, SeatedHandSide.Left);

            var samples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
            for (int id = 1; id <= 26; id++)
                samples[id - 1] = new TrackedJointSample { JointId = id, Pose = Pose.identity, IsValid = true };
            source.Submit(samples, 1.0, SeatedHandSide.Left);

            // First Drive: tracked frame + fresh ticket -> granted.
            link.DriveForTest(true);
            Assert.IsTrue(bridge.IsHostAuthorized, "tracked frame + fresh ticket grants");

            // Revoke, then present THE SAME frame again: the ticket is consumed,
            // so the stale frame cannot re-arm authority (freshness enforced).
            link.DriveForTest(false);
            Assert.IsFalse(bridge.IsHostAuthorized);
            link.DriveForTest(true);
            Assert.IsFalse(bridge.IsHostAuthorized,
                "the same frame timestamp cannot re-grant — ticket was consumed");

            // A NEW frame (fresh ticket) re-arms under a new epoch.
            source.Submit(samples, 2.0, SeatedHandSide.Left);
            link.DriveForTest(true);
            Assert.IsTrue(bridge.IsHostAuthorized, "a fresh frame re-arms authority");
            Assert.Greater(link.CurrentEpoch, 0);

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void R16_WatermarkIsBounded_NoLedgerGrowth()
        {
            var hostGo = new GameObject("hostBounded");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, src);
            host.RegisterAuthoritySource(SeatedHandSide.Right, src);

            // Push far past the r13 FIFO bound with UNIQUE identities: the
            // r16 watermark holds just ONE (epoch, sequence) pair per side,
            // so memory stays bounded trivially.
            for (int i = 1; i <= VirtualHandHost.MaxTickets + 100; i++)
            {
                Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 1000.0 + i, 1, (ulong)i, src),
                    "fresh sequence " + i + " advances the watermark");
            }

            // The r13 eviction-forgets-identity replay is CLOSED: the old
            // tuple stays refused no matter how far the stream advanced.
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 1001.0, 1, 1, src),
                "the oldest ticket NEVER re-qualifies: the watermark is monotonic");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void R13_SourceSessionEpoch_IncrementsAcrossStops()
        {
            var go = new GameObject("srcEpoch");
            var source = go.AddComponent<TrackedJointFrameSource>();
            var samples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
            for (int id = 1; id <= 26; id++)
                samples[id - 1] = new TrackedJointSample { JointId = id, Pose = Pose.identity, IsValid = true };

            source.Submit(samples, 1.0, SeatedHandSide.Left);
            Assert.AreEqual(1, source.SessionEpoch, "first open = epoch 1");
            source.Stop();
            source.Submit(samples, 2.0, SeatedHandSide.Left);
            Assert.AreEqual(2, source.SessionEpoch,
                "a new session after a stop is a NEW producer identity");

            UnityEngine.Object.DestroyImmediate(go);
        }

        // ---- r14 (hb-20261202-2020): lossless ticket identity,
        // eviction re-qualification, production Submit route ----

        [Test]
        public void R14_TicketIdentityIsLossless_DistinctProducersDoNotCollide()
        {
            var hostGo = new GameObject("hostLossless");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, src);
            host.RegisterAuthoritySource(SeatedHandSide.Right, src);

            // The r13 layout compressed epoch/seq into 16 bits and XOR-mixed
            // them into the timestamp bits — distinct identities could fold
            // onto one key. The tuple key must distinguish ALL of these:
            // same timestamp, epoch/seq pairs that agreed modulo 2^16.
            double t = 42.0;
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, t, 1, 1, src),
                "first producer frame is admitted");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, t, 1, 1, src),
                "the SAME identity is once-consumed");
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, t, 1, 65537, src),
                "seq 65537 (low 16 bits = 1) is a DISTINCT ticket, not a replay");
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, t, 65537, 1, src),
                "epoch 65537 (low 16 bits = 1) is a DISTINCT ticket");
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Right, t, 1, 1, src),
                "the other side is a DISTINCT ticket at the same stamp");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void R16_EvictedOrReplayedTickets_NeverReQualify_MonotonicWatermark()
        {
            var hostGo = new GameObject("hostEvict");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, src);
            host.RegisterAuthoritySource(SeatedHandSide.Right, src);

            // The per-side watermark is strictly monotonic within an epoch.
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 7.0, 1, 1, src),
                "ticket 1 admitted");
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 7.1, 1, 2, src),
                "ticket 2 admitted");
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 7.2, 1, 3, src),
                "ticket 3 admitted");

            // ANY replay — recent or old — is refused FOREVER within the
            // epoch; there is no eviction window that forgets identity.
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 7.2, 1, 3, src),
                "the just-granted ticket cannot be consumed twice");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 7.0, 1, 1, src),
                "an old granted ticket NEVER re-qualifies (no FIFO re-arm)");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 7.05, 1, 2, src),
                "a sequence regression is refused");

            // The other side is an INDEPENDENT watermark.
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Right, 7.0, 1, 1, src),
                "the right-hand watermark is independent");
            // A left replay still refused after right-hand traffic.
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 7.0, 1, 1, src),
                "left replays stay refused regardless of right-hand progress");

            // A genuinely NEW producer epoch legitimately re-arms.
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 9.0, 2, 1, src),
                "a new epoch re-arms the watermark from sequence 1");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 9.0, 2, 1, src),
                "and the new epoch is itself once-consumed");
            // The OLD epoch is retired: its tickets can never come back.
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 7.0, 1, 1, src),
                "the retired epoch is below the watermark");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void R14_ProductionDrill_TypesThroughSubmitAndAuthorityRoute()
        {
            // The REAL production chain: KeyboardLabSceneDriver auto-drill
            // -> TrackedJointFrameSource.Submit -> KeyboardHostAuthorityLink
            // grant -> KeyboardContactBridge.ConsumeJointFrame -> ingress.
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var ingress = UnityEngine.Object.FindObjectOfType<KeyboardContactIngress>();
            var bridge = UnityEngine.Object.FindObjectOfType<KeyboardContactBridge>();
            Assert.IsTrue(scene.IsValid() && bridge != null && ingress != null);

            var source = UnityEngine.Object.FindObjectOfType<TrackedJointFrameSource>()
                ?? new GameObject("prodSource").AddComponent<TrackedJointFrameSource>();
            var driverGo = new GameObject("prodDriver");
            var driver = driverGo.AddComponent<KeyboardLabSceneDriver>();
            var linkGo = new GameObject("prodLink");
            var link = linkGo.AddComponent<KeyboardHostAuthorityLink>();
            var hostGo = new GameObject("prodHost");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, src);
            host.RegisterAuthoritySource(SeatedHandSide.Right, src);

            // Production wiring (EditMode runs no Awake): the link owns the
            // bridge's trust gate AND the Host ticket gate — grant requires
            // a fresh once-consumed Host ticket for the submitted frame.
            link.bridge = bridge;
            link.ingress = ingress;
            link.host = host;
            link.BindSource(source, SeatedHandSide.Left);
            driver.jointFrameSource = source;
            driver.autoDrill = true;

            // An explicit LEFT-HAND plan (F=Index, D=Middle, S=Ring, A=Pinky):
            // every declared finger maps to a real tip slot on the submitted side.
            driver.plan = new[]
            {
                new KeyboardLabSceneDriver.ProbeStep { Key = 'F', Finger = KeyboardLab.Finger.LeftIndex },
                new KeyboardLabSceneDriver.ProbeStep { Key = 'D', Finger = KeyboardLab.Finger.LeftMiddle },
                new KeyboardLabSceneDriver.ProbeStep { Key = 'S', Finger = KeyboardLab.Finger.LeftRing },
                new KeyboardLabSceneDriver.ProbeStep { Key = 'A', Finger = KeyboardLab.Finger.LeftPinky },
            };

            ingress.ResetSession();

            // Two drill frames per letter (press, lift); four letters prove
            // the loop, typed keys come from the canonical seam.
            var expected = new[] { 'F', 'D', 'S', 'A' };
            var typed = new List<char>();
            for (int frame = 0; frame < expected.Length * 2; frame++)
            {
                Assert.IsTrue(driver.DrillTick(), "drill frame " + frame + " submitted");
                // The link is the SINGLE sampling point: it grants (or not)
                // from the source's REAL submitted frame. DriveForTest is a
                // pure state-machine seam — the production Update's consume
                // step is explicit here.
                link.DriveForTest(true);
                if (bridge.IsHostAuthorized) bridge.ConsumeJointFrame();
                ingress.Counters(out var confirmed, out var dup, out var missed, out var cancelled, out var staleUp);
                typed.Clear();
                typed.AddRange(ingress.Text);
            }

            Assert.IsTrue(bridge.IsHostAuthorized,
                "the authority granted from the production Submit frames");
            Assert.AreEqual(new string(expected), ingress.Text,
                "each press/lift frame PAIR typed its declared key through the authority route");

            UnityEngine.Object.DestroyImmediate(driverGo);
            UnityEngine.Object.DestroyImmediate(linkGo);
            UnityEngine.Object.DestroyImmediate(hostGo);
            if (source.gameObject.name == "prodSource")
                UnityEngine.Object.DestroyImmediate(source.gameObject);
        }

        // ---- r15 (hb-20261202-2219): the Host HOLDS the current per-hand
        // authorized source; tickets bind to it ----

        [Test]
        public void R15_TicketFromUnregisteredOrSwappedSource_IsRefused()
        {
            var hostGo = new GameObject("hostSrcBind");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var registered = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, registered);

            // The REGISTERED source presents: granted.
            Assert.IsTrue(host.TakeFrameAuthority(
                SeatedHandSide.Left, 10.0, 1, 1, registered),
                "the registered source is granted");

            // An UNREGISTERED source presenting the same identity: refused.
            var stranger = new FakeJointSource();
            Assert.IsFalse(host.TakeFrameAuthority(
                SeatedHandSide.Left, 10.0, 1, 1, stranger),
                "an unregistered source can never grant");

            // SWITCH: re-registering a new source disowns the old one.
            host.RegisterAuthoritySource(SeatedHandSide.Left, stranger);
            Assert.IsFalse(host.TakeFrameAuthority(
                SeatedHandSide.Left, 11.0, 1, 2, registered),
                "the OLD source is disowned after the switch");
            Assert.IsTrue(host.TakeFrameAuthority(
                SeatedHandSide.Left, 11.0, 1, 2, stranger),
                "the NEW source is the authorized one");

            // DISOWN: unregistering (null) closes the hand entirely.
            host.RegisterAuthoritySource(SeatedHandSide.Left, null);
            Assert.IsFalse(host.TakeFrameAuthority(
                SeatedHandSide.Left, 12.0, 1, 3, stranger),
                "a disowned hand grants nothing");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void R15_AutoDrillSubmit_BindsTheRegisteredSource()
        {
            // The production chain end-to-end: the driver auto-drill Submit
            // point feeds frames THROUGH the registered source; the link
            // presents tickets bound to it and the host grants.
            var sourceGo = new GameObject("drillSource");
            var source = sourceGo.AddComponent<TrackedJointFrameSource>();
            var hostGo = new GameObject("drillHost");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            host.RegisterAuthoritySource(SeatedHandSide.Left, source);

            var samples = new TrackedJointSample[TrackedJointSourceSeam.JointCount];
            for (int id = 1; id <= 26; id++)
                samples[id - 1] = new TrackedJointSample { JointId = id, Pose = Pose.identity, IsValid = true };
            source.Submit(samples, 1.0, SeatedHandSide.Left);

            // The link-style presentation: bound to the registered source.
            Assert.IsTrue(host.TakeFrameAuthority(
                SeatedHandSide.Left, source.Timestamp, source.ProducerEpoch,
                source.ProducerSequence, source),
                "the auto-drill bound ticket is granted");

            // A DIFFERENT source replaying the identity is refused.
            var impostorGo = new GameObject("impostorSource");
            var impostor = impostorGo.AddComponent<TrackedJointFrameSource>();
            impostor.Submit(samples, 1.0, SeatedHandSide.Left);
            Assert.IsFalse(host.TakeFrameAuthority(
                SeatedHandSide.Left, impostor.Timestamp, impostor.ProducerEpoch,
                impostor.ProducerSequence, impostor),
                "an impostor producer cannot reuse the identity");

            UnityEngine.Object.DestroyImmediate(hostGo);
            UnityEngine.Object.DestroyImmediate(sourceGo);
            UnityEngine.Object.DestroyImmediate(impostorGo);
        }

        // ---- r17 (hb-20261203 review): source-lifecycle authority semantics ----

        [Test]
        public void R17_ReplacementSourceStartingANormalEpochStream_IsAdmitted()
        {
            var hostGo = new GameObject("r17host");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var oldSrc = new FakeJointSource();
            var newSrc = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, oldSrc);
            host.RegisterAuthoritySource(SeatedHandSide.Right, oldSrc);

            // The old source drives its watermark deep into epoch 1.
            for (ulong i = 1; i <= 10; i++)
                Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 1.0 + i, 1, i, oldSrc),
                    "old source frame " + i + " admitted");

            // A REAL replacement source (re-registration) starting its own
            // NORMAL (epoch=1, seq=1) stream must be ADMITTED - the r16
            // watermark keyed only to the side would refuse it forever.
            host.RegisterAuthoritySource(SeatedHandSide.Left, newSrc);
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 50.0, 1, 1, newSrc),
                "a real replacement source starts its own epoch-1 stream at seq 1");

            // The OLD source is now disowned: its tickets grant nothing.
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 51.0, 1, 11, oldSrc),
                "the old source is not the registered authority anymore");

            // The new source's own watermark is once-consumed.
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 50.0, 1, 1, newSrc),
                "the replacement source's first ticket is once-consumed");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void R17_ReRegisteredSameSource_RearmsWatermark()
        {
            var hostGo = new GameObject("r17hostB");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Right, src);
            for (ulong i = 1; i <= 5; i++)
                Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Right, 1.0 + i, 3, i, src),
                    "epoch 3 frame " + i + " admitted");

            // Unregister (disown) then re-register the SAME source: the
            // review's "unregister/re-register preserves old watermark"
            // must be closed - a fresh session re-arms from seq 1.
            host.RegisterAuthoritySource(SeatedHandSide.Right, null);
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Right, 9.0, 3, 6, src),
                "while disowned nothing grants");
            host.RegisterAuthoritySource(SeatedHandSide.Right, src);
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Right, 9.0, 3, 1, src),
                "re-registration re-arms: seq 1 of a fresh session admitted");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void R17_UnspecifiedSide_IsInvalid_NotRightAlias()
        {
            var hostGo = new GameObject("r17hostC");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Right, src);

            // The old (side == Left ? 0 : 1) mapping aliased Unspecified
            // and any unknown value onto Right; now it must refuse.
            Assert.IsFalse(host.TakeFrameAuthority(
                (SeatedHandSide)0, 1.0, 1, 1, src),
                "Unspecified side grants nothing (no Right alias)");
            Assert.IsFalse(host.TakeFrameAuthority(
                (SeatedHandSide)99, 1.0, 1, 1, src),
                "an unknown side value grants nothing");
            // The legitimate right hand still works.
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Right, 1.0, 1, 1, src),
                "the real Right side still grants");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void R17_TimeRegressingNewerTuple_IsRefused()
        {
            var hostGo = new GameObject("r17hostD");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, src);

            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 10.0, 1, 1, src),
                "frame at t=10 admitted; time anchor set");
            // A NEWER (epoch, seq) tuple whose clock REGRESSES must not
            // launder through the watermark.
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 9.0, 1, 2, src),
                "newer seq with a regressed timestamp is refused");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 5.0, 2, 1, src),
                "a newer epoch with a regressed timestamp is refused too");
            // Forward time still advances.
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 10.1, 1, 2, src),
                "monotonic time with a newer seq admits");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        // ---- r18 (hb-20261203 review): same-source re-registration is
        // idempotent; the anchors survive unless the identity changes ----

        [Test]
        public void R18_SameSourceReregistration_PreservesAnchors_OldTupleStaysRefused()
        {
            var hostGo = new GameObject("r18host");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, src);
            int generationBefore = host.SourceGeneration(SeatedHandSide.Left);

            // Drive the watermark deep into epoch 3 at t=6.
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 6.0, 3, 5, src),
                "the source's stream admits");

            // THE COUNTEREXAMPLE: re-register the SAME source — this must
            // NOT erase the anchors, or an old replayed tuple (3,1,t=2)
            // would be admitted ("both replay and time anchors erased").
            host.RegisterAuthoritySource(SeatedHandSide.Left, src);

            Assert.AreEqual(generationBefore, host.SourceGeneration(SeatedHandSide.Left),
                "a same-source re-register does NOT bump the generation");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 2.0, 3, 1, src),
                "the old tuple stays refused: the replay anchor was preserved");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 6.0, 3, 5, src),
                "the granted ticket stays once-consumed");

            // A genuinely NEW tuple on the same stream still admits: the
            // idempotent re-register did not break the live stream.
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 7.0, 3, 6, src),
                "the live stream continues normally after an idempotent re-register");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

        [Test]
        public void R18_DisownAndRealReplacement_StillResetAnchors()
        {
            var hostGo = new GameObject("r18hostB");
            var host = hostGo.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;
            var src = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, src);
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 6.0, 3, 5, src));
            int generationAfterFirst = host.SourceGeneration(SeatedHandSide.Left);

            // DISOWN (null): a real lifecycle event — the generation bumps
            // and the disowned source grants nothing afterwards.
            host.RegisterAuthoritySource(SeatedHandSide.Left, null);
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 7.0, 3, 6, src),
                "a disowned source grants nothing");

            // REAL replacement: a fresh source starting (epoch=1, seq=1)
            // admits, and the generation reflects the new identity.
            var replacement = new FakeJointSource();
            host.RegisterAuthoritySource(SeatedHandSide.Left, replacement);
            Assert.Greater(host.SourceGeneration(SeatedHandSide.Left), generationAfterFirst,
                "the generation reflects the identity replacement");
            Assert.IsTrue(host.TakeFrameAuthority(SeatedHandSide.Left, 8.0, 1, 1, replacement),
                "the replacement source starts its own epoch-1 stream at seq 1");
            Assert.IsFalse(host.TakeFrameAuthority(SeatedHandSide.Left, 8.0, 1, 1, replacement),
                "the replacement's first ticket is once-consumed");

            UnityEngine.Object.DestroyImmediate(hostGo);
        }

    }
}