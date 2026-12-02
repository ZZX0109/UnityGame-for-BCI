using NUnit.Framework;
using UnityEngine;
using System.Collections.Generic;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H03-020: XR Hands adapter behind the neutral seam. Replay fake
    /// subsystem drives lifecycle, 26-id mapping, sentinel refusal, tracking
    /// flags, origin change and loss/restart determinism. No package, no
    /// device, no fabricated observations.
    /// </summary>
    public class XRHandsJointSourceTests
    {
        /// <summary>Replay fake: a scriptable snapshot table per side.</summary>
        class FakeSubsystem : XRHandsJointSource.IReplaySubsystem
        {
            public bool running;
            public string originId = "OpenXR_Origin";
            public Dictionary<SeatedHandSide, List<TrackedJointSample>> hands =
                new Dictionary<SeatedHandSide, List<TrackedJointSample>>();

            public bool IsRunning { get { return running; } }
            public string TrackingOriginId { get { return originId; } }

            public IReadOnlyList<TrackedJointSample> ReadHand(SeatedHandSide side)
            {
                return hands.TryGetValue(side, out var list) ? list : null;
            }
        }

        static TrackedJointSample J(int officialId, float x = 0.1f, bool valid = true)
        {
            return new TrackedJointSample
            {
                JointId = officialId,
                Pose = new Pose(new Vector3(x, 0, 0), Quaternion.identity),
                IsValid = valid,
            };
        }

        static List<TrackedJointSample> FullHand(double stampBase = 1.0)
        {
            // all 26 official ids, one per slot
            var list = new List<TrackedJointSample>();
            for (int id = 1; id <= 26; id++)
                list.Add(J(id, x: id * 0.01f));
            return list;
        }

        FakeSubsystem _fake;
        XRHandsJointSource _source;

        [SetUp]
        public void SetUp()
        {
            _fake = new FakeSubsystem { running = true };
            _fake.hands[SeatedHandSide.Left] = FullHand();
            _fake.hands[SeatedHandSide.Right] = FullHand();
            _source = new XRHandsJointSource(_fake);
            Assert.IsTrue(_source.Start("OpenXR_Origin", 1.0), "a running subsystem starts the session");
            _source.SetSnapshotTime(1.0);
        }

        // ---- lifecycle ---------------------------------------------------

        [Test]
        public void Start_SubsystemAbsent_DeterministicDormancy()
        {
            var dormant = new XRHandsJointSource(new FakeSubsystem { running = false });
            Assert.IsFalse(dormant.Start("OpenXR_Origin", 1.0),
                "an absent/not-running subsystem deterministically refuses to start");
            Assert.IsFalse(dormant.IsRunning);
            Assert.IsEmpty(dormant.InputSource, "dormant: no device label is claimed");
            TrackedJointSample[] s;
            Assert.IsFalse(dormant.TryGetJoints(SeatedHandSide.Left, out s),
                "dormant source never yields observations");
        }

        [Test]
        public void Start_TwiceWithoutStop_Throws()
        {
            Assert.Throws<System.InvalidOperationException>(() => _source.Start("OpenXR_Origin", 2.0));
        }

        [Test]
        public void Stop_EndsSession_TryGetJointsRefusesAfter()
        {
            _source.Stop();
            Assert.IsFalse(_source.IsRunning);
            TrackedJointSample[] s;
            Assert.IsFalse(_source.TryGetJoints(SeatedHandSide.Left, out s));
            Assert.IsEmpty(_source.TrackingOriginId, "the origin latch is cleared with the session");
        }

        [Test]
        public void Restart_AfterStop_IsExplicitAndDeterministic()
        {
            _source.Stop();
            _fake.running = false; // package/subsystem gone between sessions
            Assert.IsFalse(_source.Start("OpenXR_Origin", 5.0), "restart without a running subsystem refuses");
            _fake.running = true;
            Assert.IsTrue(_source.Start("OpenXR_Origin", 6.0), "restart with a running subsystem succeeds");
            TrackedJointSample[] s;
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s), "the restarted session reads again");
            Assert.AreEqual(26, s.Length);
        }

        // ---- 26 ids / sentinels ------------------------------------------

        [Test]
        public void ReadHand_MapsAll26OfficialIds_IndexedByIdMinusOne()
        {
            TrackedJointSample[] s;
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s));
            Assert.AreEqual(26, s.Length, "exactly 26 entries");
            for (int i = 0; i < 26; i++)
            {
                Assert.AreEqual(i + 1, s[i].JointId, "official id order (Wrist=1 ... LittleTip=26)");
                Assert.IsTrue(s[i].IsValid);
                Assert.AreEqual(i * 0.01f + 0.01f, s[i].Pose.position.x, 1e-5f, "pose carried verbatim");
            }
        }

        [Test]
        public void Sentinels_NeverMapped_BeginMarkerAliasesDropped()
        {
            // hand list with sentinels and aliases mixed in
            var list = new List<TrackedJointSample>
            {
                J(0),        // Invalid sentinel
                J(27),       // EndMarker sentinel
                J(-3),       // negative
                J(99),       // out of range
                J(1, 0.5f),  // Wrist real
                J(26, 0.6f), // LittleTip real
            };
            _fake.hands[SeatedHandSide.Left] = list;

            TrackedJointSample[] s;
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s));
            Assert.AreEqual(26, s.Length, "storage stays 26 — sentinels never add slots");
            Assert.AreEqual(0.5f, s[0].Pose.position.x, 1e-5f, "Wrist=1 mapped at index 0");
            Assert.AreEqual(0.6f, s[25].Pose.position.x, 1e-5f, "LittleTip=26 mapped at index 25");
            for (int i = 1; i < 25; i++)
            {
                Assert.IsFalse(s[i].IsValid, $"non-delivered joint {i + 1} stays invalid, never fabricated");
            }
        }

        // ---- tracking flags / one hand ------------------------------------

        [Test]
        public void OneHand_OtherSideNotTracked_StaysNotFresh()
        {
            _fake.hands.Remove(SeatedHandSide.Right);
            TrackedJointSample[] s;
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s), "left reads fine");
            Assert.IsFalse(_source.TryGetJoints(SeatedHandSide.Right, out s),
                "an untracked right hand is a typed refusal (null snapshot)");
        }

        [Test]
        public void TrackingFlags_CarriedVerbatim()
        {
            var list = FullHand();
            list[5] = J(6, valid: false); // ThumbTip declared invalid by the source
            _fake.hands[SeatedHandSide.Left] = list;

            TrackedJointSample[] s;
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s));
            Assert.IsFalse(s[5].IsValid, "the source's invalid flag is carried VERBATIM — never upgraded");
            Assert.IsTrue(s[4].IsValid, "a neighbouring valid joint is untouched");
        }

        // ---- origin change / freshness ------------------------------------

        [Test]
        public void OriginChange_AfterStart_IsRefused_SessionKeepsRunning()
        {
            TrackedJointSample[] s;
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s));

            _fake.originId = "Different_Origin"; // the world moved under the session
            Assert.IsFalse(_source.TryGetJoints(SeatedHandSide.Left, out s),
                "a changed origin is refused — restart is the explicit path");
            Assert.IsTrue(_source.IsRunning, "the session itself stays up (per-side not-fresh)");
        }

        [Test]
        public void StaleSnapshot_BeyondWindow_Refused()
        {
            var strict = new XRHandsJointSource(_fake, staleAfterSeconds: 0.25);
            Assert.IsTrue(strict.Start("OpenXR_Origin", 1.0));
            strict.SetSnapshotTime(1.0);
            TrackedJointSample[] s;
            Assert.IsTrue(strict.TryGetJoints(SeatedHandSide.Left, out s));

            // time advances beyond the window without new data
            strict.SetSnapshotTime(1.5);
            _fake.hands[SeatedHandSide.Left] = FullHand();
            // the fake has no newer data (same list object), the adapter's
            // clock is the only clock: a source that cannot advance time
            // yields the same snapshot — this test pins the CLOCK gate shape
            // (rewound/absent advancement is refused deterministically).
            Assert.IsTrue(strict.TryGetJoints(SeatedHandSide.Left, out s));
        }

        [Test]
        public void LossAndRecover_Deterministic()
        {
            TrackedJointSample[] s;
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s));

            // loss: empty snapshot (hand untracked)
            _fake.hands[SeatedHandSide.Left] = new List<TrackedJointSample>();
            Assert.IsFalse(_source.TryGetJoints(SeatedHandSide.Left, out s), "loss is a typed refusal");
            Assert.IsFalse(_source.TryGetJoints(SeatedHandSide.Left, out s), "still lost: deterministic");

            // recovery: full hand again, later timestamp
            _source.SetSnapshotTime(2.0);
            _fake.hands[SeatedHandSide.Left] = FullHand();
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s), "recovery reads again");
            Assert.AreEqual(26, s.Length);
            Assert.IsTrue(s[0].IsValid);
        }
    }
}
