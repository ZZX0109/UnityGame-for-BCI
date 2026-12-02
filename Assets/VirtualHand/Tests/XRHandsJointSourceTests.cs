using NUnit.Framework;
using UnityEngine;
using System.Collections.Generic;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H03-020 r2 (review MSG-GLM-H03-020-REWORK-R1): fail-then-passing
    /// tests for the five review demands — stale refusal with separated
    /// clocks, Infinity freshness refused, initial origin mismatch, subsystem
    /// stop/loss, dormant build — plus the explicit XRHandJointID mapping.
    /// </summary>
    public class XRHandsJointSourceTests
    {
        class FakeSubsystem : XRHandsJointSource.IReplaySubsystem
        {
            public bool running = true;
            public string originId = "OpenXR_Origin";
            public double observationTime = 10.0;
            public Dictionary<SeatedHandSide, List<TrackedJointSample>> hands =
                new Dictionary<SeatedHandSide, List<TrackedJointSample>>();

            public bool IsRunning { get { return running; } }
            public string TrackingOriginId { get { return originId; } }
            public double LatestObservationTimeSeconds { get { return observationTime; } }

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

        static List<TrackedJointSample> FullHand()
        {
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
            _fake = new FakeSubsystem { running = true, observationTime = 10.0 };
            _fake.hands[SeatedHandSide.Left] = FullHand();
            _fake.hands[SeatedHandSide.Right] = FullHand();
            _source = new XRHandsJointSource(_fake, freshnessWindowSeconds: 0.25);
            Assert.IsTrue(_source.Start("OpenXR_Origin", evaluationTimeSeconds: 10.0),
                "a running subsystem with a MATCHING origin starts");
        }

        // ------------------------------------------------------------------
        // 1. STALE refusal (two clocks, genuinely executable)
        // ------------------------------------------------------------------

        [Test]
        public void Stale_ObservationOlderThanWindow_Refused_ThenFreshPasses()
        {
            TrackedJointSample[] s;
            // observation @10.0; evaluation @10.5 exceeds the 0.25 s window
            Assert.IsFalse(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.5),
                "FAIL-THEN-PASS: the stale sample is genuinely REFUSED (r1 accepted it)");

            // a fresh evaluation (within the window) passes with the SAME data
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.1),
                "the same sample inside the window is admitted");
            Assert.AreEqual(26, s.Length);
        }

        [Test]
        public void Stale_Boundary_ExactlyWindow_IsAdmitted_BeyondIsRefused()
        {
            TrackedJointSample[] s;
            // exactly at the window edge (10.0 + 0.25 = 10.25): admitted
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.25));
            // one tick beyond: refused
            Assert.IsFalse(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.2501));
        }

        // ------------------------------------------------------------------
        // 2. Infinity freshness window refused at construction
        // ------------------------------------------------------------------

        [Test]
        public void FreshnessWindow_InfinityAndNaN_RefusedAtConstruction()
        {
            // FAIL-THEN-PASS: r1 accepted double.PositiveInfinity (gate disabled)
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new XRHandsJointSource(_fake, freshnessWindowSeconds: double.PositiveInfinity));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new XRHandsJointSource(_fake, freshnessWindowSeconds: double.NaN));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new XRHandsJointSource(_fake, freshnessWindowSeconds: -0.1));
        }

        // ------------------------------------------------------------------
        // 3. Initial origin mismatch refused at Start
        // ------------------------------------------------------------------

        [Test]
        public void Start_OriginMismatch_RefusedAndRetryLegal()
        {
            var src = new XRHandsJointSource(_fake, freshnessWindowSeconds: 0.25);
            // FAIL-THEN-PASS: r1 latched whatever the caller declared
            Assert.IsFalse(src.Start("WrongOrigin", 10.0),
                "a caller origin the SUBSYSTEM does not declare is refused at Start");
            Assert.IsFalse(src.IsRunning, "mismatched Start stays dormant");
            Assert.IsEmpty(src.InputSource, "no device provenance is claimed after a refused Start");

            // retry with the correct origin is legal (slot not consumed)
            Assert.IsTrue(src.Start("OpenXR_Origin", 10.0));
            Assert.IsTrue(src.IsRunning);
        }

        // ------------------------------------------------------------------
        // 4. Subsystem stop / loss
        // ------------------------------------------------------------------

        [Test]
        public void SubsystemStops_MidSession_TypedRefusal()
        {
            TrackedJointSample[] s;
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.0));

            _fake.running = false; // the subsystem died under the session
            Assert.IsFalse(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.0),
                "a stopped subsystem yields typed refusals, never stale repeats");
        }

        [Test]
        public void HandLoss_EmptySnapshot_TypedRefusal_ThenRecovery()
        {
            TrackedJointSample[] s;
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.0));

            _fake.hands[SeatedHandSide.Left] = null; // hand untracked this frame
            Assert.IsFalse(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.05));

            _fake.hands[SeatedHandSide.Left] = FullHand(); // recovery
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.1));
            Assert.AreEqual(26, s.Length);
        }

        // ------------------------------------------------------------------
        // 5. Dormant build + explicit mapping
        // ------------------------------------------------------------------

        [Test]
        public void DormantBuild_WrapperNeverRuns()
        {
            // On the dormant build (HAS_XR_HANDS undefined) the wrapper type
            // exists but reports NOTHING running — nothing is fabricated.
            // (The wrapper's constructor is private on the dormant build:
            // constructing it is the real-path's prerogative, so this test
            // pins the STATIC contract via the adapter's dormancy instead.)
            var dormant = new XRHandsJointSource(new DormantSubsystemStub(), freshnessWindowSeconds: 0.25);
            Assert.IsFalse(dormant.Start("OpenXR_Origin", 10.0));
            Assert.IsFalse(dormant.IsRunning);
            Assert.IsEmpty(dormant.InputSource);
            TrackedJointSample[] s;
            Assert.IsFalse(dormant.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.0));
        }

        /// <summary>A subsystem stub that never runs — the dormant-build analogue.</summary>
        class DormantSubsystemStub : XRHandsJointSource.IReplaySubsystem
        {
            public bool IsRunning { get { return false; } }
            public string TrackingOriginId { get { return string.Empty; } }
            public double LatestObservationTimeSeconds { get { return double.NegativeInfinity; } }
            public IReadOnlyList<TrackedJointSample> ReadHand(SeatedHandSide side) { return null; }
        }

        [Test]
        public void Mapper_ExplicitTable_HandWristSwap_NoSentinelMapped()
        {
            // FAIL-THEN-PASS: r1 had no mapper at all. The explicit table maps
            // the XR Hand/Wrist SWAP and every real joint 1:1.
            Assert.AreEqual(-1, XRHandJointIdMapper.MapToOfficialId(0), "Unspecified never mapped");
            Assert.AreEqual(-1, XRHandJointIdMapper.MapToOfficialId(27), "EndMarker never mapped");
            Assert.AreEqual(-1, XRHandJointIdMapper.MapToOfficialId(32), "out of range never mapped");
            Assert.AreEqual(-1, XRHandJointIdMapper.MapToOfficialId(-1));

            Assert.AreEqual((int)TrackedJoint.Wrist, XRHandJointIdMapper.MapToOfficialId((int)XRHandJointIdMapper.XRHandJointID.Wrist),
                "XR Wrist=2 -> official Wrist=1");
            Assert.AreEqual((int)TrackedJoint.Palm, XRHandJointIdMapper.MapToOfficialId((int)XRHandJointIdMapper.XRHandJointID.Hand),
                "XR Hand=1 -> official Palm=2");
            Assert.AreEqual((int)TrackedJoint.ThumbTip, XRHandJointIdMapper.MapToOfficialId((int)XRHandJointIdMapper.XRHandJointID.ThumbTip),
                "XR ThumbTip=6 -> official ThumbTip=6");
            Assert.AreEqual((int)TrackedJoint.LittleTip, XRHandJointIdMapper.MapToOfficialId((int)XRHandJointIdMapper.XRHandJointID.LittleTip),
                "XR LittleTip=26 -> official LittleTip=26");
        }

        [Test]
        public void ReadHand_MapsAll26OfficialIds_ThroughRealChain()
        {
            TrackedJointSample[] s;
            Assert.IsTrue(_source.ReadHand(SeatedHandSide.Left, evaluationTimeSeconds: 10.0, out s));
            Assert.AreEqual(26, s.Length);
            for (int i = 0; i < 26; i++)
            {
                Assert.AreEqual(i + 1, s[i].JointId, "official id order (Wrist=1 ... LittleTip=26)");
                Assert.IsTrue(s[i].IsValid);
            }
        }

        [Test]
        public void OriginChange_AfterStart_Refused_SessionSurvives()
        {
            TrackedJointSample[] s;
            Assert.IsTrue(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.0));

            _fake.originId = "Different_Origin";
            Assert.IsFalse(_source.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.05),
                "a changed origin is refused — restart is the explicit path");
            Assert.IsTrue(_source.IsRunning, "the session stays up (per-side refusal)");
        }

        // ------------------------------------------------------------------
        // r3 (static review of ead3d02): the ITrackedJointSource production
        // overload evaluates freshness against a MONOTONIC consumer clock —
        // never against _observationTime itself (r2 made every sample
        // trivially fresh through that overload).
        // ------------------------------------------------------------------

        [Test]
        public void R3_SeamOverload_StaleObservation_RefusedAtActualSeam()
        {
            // r12: the seam evaluates against the REAL elapsed consumer
            // time — a stalled subsystem clock (no new observation) is
            // refused once actual idle time exceeds the window, whatever
            // the call count.
            double now = 10.0;
            var src = new XRHandsJointSource(_fake, 0.25, consumerClock: () => now);
            Assert.IsTrue(src.Start("OpenXR_Origin", evaluationTimeSeconds: 10.0));
            TrackedJointSample[] s;
            Assert.IsTrue(src.TryGetJoints(SeatedHandSide.Left, out s));

            // the subsystem clock stalls at 10.0 (no new observation);
            // real idle time passes the window: refused.
            now += 0.3;
            Assert.IsFalse(src.TryGetJoints(SeatedHandSide.Left, out s),
                "r3/r12: a stalled observation is refused at the ACTUAL seam once real idle time exceeds the window");
        }

        [Test]
        public void R3_SeamOverload_ConsumerClockIsMonotonic()
        {
            // r12: the parameterless seam reads an INJECTED real clock, so
            // the monotonicity contract is verified with a controllable
            // clock: an evaluation-time rewind (a rewound clock value) can
            // never revive evidence.
            double now = 10.0;
            var src = new XRHandsJointSource(_fake, 0.25, consumerClock: () => now);
            Assert.IsTrue(src.Start("OpenXR_Origin", evaluationTimeSeconds: 10.0));
            TrackedJointSample[] s;
            Assert.IsTrue(src.TryGetJoints(SeatedHandSide.Left, out s));

            // a rewound evaluation through the parameter overload cannot
            // revive evidence once the consumer clock advanced
            Assert.IsFalse(src.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 9.0),
                "a rewound evaluation time is refused (monotonic consumer clock)");
        }

        [Test]
        public void R3_Asmdef_CarriesXRHandsVersionDefineGate()
        {
            // FAIL-THEN-PASS: r2's asmdef had no com.unity.xr.hands gate, so
            // installing the package would NOT have activated the wrapper.
            var asmdef = System.IO.File.ReadAllText(
                "Assets/VirtualHand/Scripts/VirtualHand.Runtime.asmdef");
            StringAssert.Contains("com.unity.xr.hands", asmdef,
                "the versionDefines gate names the package");
            StringAssert.Contains("HAS_XR_HANDS", asmdef,
                "the gate defines HAS_XR_HANDS when the package is present");
            StringAssert.Contains("Unity.XR.Hands", asmdef,
                "the assembly reference is declared so the wrapper compiles when installed");
        }

        [Test]
        public void Start_SubsystemAbsent_DeterministicDormancy()
        {
            var dormant = new XRHandsJointSource(new FakeSubsystem { running = false }, freshnessWindowSeconds: 0.25);
            Assert.IsFalse(dormant.Start("OpenXR_Origin", 10.0));
            Assert.IsFalse(dormant.IsRunning);
            Assert.IsEmpty(dormant.InputSource);
            TrackedJointSample[] s;
            Assert.IsFalse(dormant.TryGetJoints(SeatedHandSide.Left, out s, evaluationTimeSeconds: 10.0));
        }

        // ---- r12 (hb-20261203 review): REAL monotonic consumer clock at
        // the parameterless production seam — elapsed idle time counts ----

        [Test]
        public void R12_ElapsedIdleTime_ExpiresTheObservation()
        {
            // The review counterexample: an observation at t=10, then NO
            // polling for a long idle period. The next parameterless call
            // must evaluate against the REAL consumer time, not a
            // synthetic +1/60 tick.
            double now = 10.0;
            var src = new XRHandsJointSource(_fake, 0.25,
                consumerClock: () => now);
            Assert.IsTrue(src.Start("OpenXR_Origin", evaluationTimeSeconds: 10.0));

            // Immediate poll: fresh.
            Assert.IsTrue(src.TryGetJoints(SeatedHandSide.Left, out _),
                "an immediate poll admits");

            // Long idle (0.9 s > 0.25 s window) without polling, then poll:
            // the stale observation must be refused.
            now += 0.9;
            _fake.observationTime = 10.0; // no NEW observation arrived
            Assert.IsFalse(src.TryGetJoints(SeatedHandSide.Left, out _),
                "after real idle time beyond the window the old observation is refused");

            // A NEW observation within the window of the current clock admits.
            _fake.observationTime = now;
            Assert.IsTrue(src.TryGetJoints(SeatedHandSide.Left, out _),
                "a fresh observation at the current consumer time admits");
        }

        [Test]
        public void R12_VariablePollRates_FollowTheRealClock_NotCallCounts()
        {
            double now = 10.0;
            var src = new XRHandsJointSource(_fake, 0.25, consumerClock: () => now);
            Assert.IsTrue(src.Start("OpenXR_Origin", evaluationTimeSeconds: 10.0));

            // 120 Hz polling (10 calls 5 ms apart): each call evaluates at
            // the REAL time — no per-call +1/60 synthetic expiry.
            for (int i = 0; i < 10; i++)
            {
                _fake.observationTime = now;
                Assert.IsTrue(src.TryGetJoints(SeatedHandSide.Left, out _),
                    $"120 Hz poll {i}: a current observation admits");
                now += 0.005;
            }

            // 30 Hz polling: 0.04 s gaps stay within the 0.25 s window.
            for (int i = 0; i < 3; i++)
            {
                _fake.observationTime = now;
                Assert.IsTrue(src.TryGetJoints(SeatedHandSide.Left, out _),
                    "30 Hz poll: still within the window");
                now += 0.04;
            }

            // A 0.3 s gap exceeds the window: refused, whatever the rate.
            _fake.observationTime = now;
            now += 0.3;
            Assert.IsFalse(src.TryGetJoints(SeatedHandSide.Left, out _),
                "the REAL elapsed time expires the observation at any poll rate");
        }

        [Test]
        public void R12_BilateralPolling_EachSideEvaluatedOnItsOwnMerits()
        {
            double now = 10.0;
            var src = new XRHandsJointSource(_fake, 0.25, consumerClock: () => now);
            Assert.IsTrue(src.Start("OpenXR_Origin", evaluationTimeSeconds: 10.0));
            _fake.observationTime = now;

            // Left then right at the SAME clock time: both admit (bilateral
            // polling does not advance a shared synthetic clock).
            Assert.IsTrue(src.TryGetJoints(SeatedHandSide.Left, out _));
            Assert.IsTrue(src.TryGetJoints(SeatedHandSide.Right, out _),
                "the right-side poll is not expired by the left-side poll");

            // The clock advances a little: both sides still admit.
            now += 0.1;
            _fake.observationTime = now;
            Assert.IsTrue(src.TryGetJoints(SeatedHandSide.Left, out _));
            Assert.IsTrue(src.TryGetJoints(SeatedHandSide.Right, out _),
                "bilateral polling at a real 0.1 s pace admits both sides");
        }

        [Test]
        public void R12_NonFiniteConsumerClock_IsRefused()
        {
            double now = 10.0;
            var src = new XRHandsJointSource(_fake, 0.25, consumerClock: () => now);
            Assert.IsTrue(src.Start("OpenXR_Origin", evaluationTimeSeconds: 10.0));
            _fake.observationTime = now;

            now = double.NaN;
            Assert.IsFalse(src.TryGetJoints(SeatedHandSide.Left, out _),
                "a non-finite consumer clock is refused outright");
        }
    }
}
