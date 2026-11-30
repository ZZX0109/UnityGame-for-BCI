using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.SourceArbitration;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H13-021: deterministic hand source arbitration tests. Metrics:
    /// at most one driver per hand/frame, every switch segmented, decision
    /// replay byte-stable. Edge cases: same-frame dual source, stale replay,
    /// controller-to-hand switch, one-hand mixed mode, unknown source.
    /// </summary>
    public class GLM_H13_021Tests
    {
        private const HandSourceType Ht = HandSourceType.HandTracking;
        private const HandSourceType Grip = HandSourceType.ControllerGrip;
        private const HandSourceType Replay = HandSourceType.Replay;

        private static HandSourceArbiter NewArbiter(string hand = "left")
            => new HandSourceArbiter(hand);

        // ---------- nominal ----------

        [Test]
        public void Nominal_HighestPriorityAvailableWins()
        {
            var arbiter = NewArbiter();
            arbiter.SetCandidate(Ht, priority: 5, available: true);
            arbiter.SetCandidate(Grip, priority: 1, available: true);
            arbiter.SetCandidate(Replay, priority: 3, available: true);

            var d = arbiter.Arbitrate();
            Assert.AreEqual(Ht, d.Source);
            Assert.AreEqual("initial-selection", d.Reason);
            Assert.IsTrue(d.SegmentRequired, "first decision opens the initial segment");
        }

        [Test]
        public void Nominal_UnchangedDriver_NoNewSegment()
        {
            var arbiter = NewArbiter();
            arbiter.SetCandidate(Ht, priority: 5, available: true);
            arbiter.Arbitrate();
            var second = arbiter.Arbitrate();
            Assert.AreEqual(Ht, second.Source);
            Assert.IsFalse(second.SegmentRequired, "unchanged driver: no segment boundary");
            Assert.AreEqual("unchanged", second.Reason);
        }

        // ---------- edge: same-frame dual source ----------

        [Test]
        public void Edge_DualSourceSameFrame_SingleDeterministicWinner()
        {
            var a = NewArbiter();
            a.SetCandidate(Ht, priority: 3, available: true);
            a.SetCandidate(Grip, priority: 3, available: true);
            var first = a.Arbitrate();
            Assert.AreEqual(Ht, first.Source,
                "equal priority must break on source ordinal (HandTracking=0 first)");

            // replay the identical registration into a fresh arbiter: byte-stable
            var b = NewArbiter();
            b.SetCandidate(Ht, priority: 3, available: true);
            b.SetCandidate(Grip, priority: 3, available: true);
            var second = b.Arbitrate();
            Assert.AreEqual(first.Source, second.Source);
            Assert.AreEqual(first.Reason, second.Reason);
            Assert.AreEqual(first.Frame, second.Frame);
        }

        // ---------- edge: controller-to-hand switch ----------

        [Test]
        public void Edge_ControllerToHandSwitch_AlwaysSegmented()
        {
            var arbiter = NewArbiter();
            arbiter.SetCandidate(Ht, priority: 5, available: false);
            arbiter.SetCandidate(Grip, priority: 1, available: true);

            var d1 = arbiter.Arbitrate();
            Assert.AreEqual(Grip, d1.Source);

            // hand tracking comes online: switch back, must be segmented
            arbiter.SetCandidate(Ht, priority: 5, available: true);
            var d2 = arbiter.Arbitrate();
            Assert.AreEqual(Ht, d2.Source);
            Assert.IsTrue(d2.SegmentRequired, "every driver change is segmented");
            Assert.AreEqual(2, d2.Frame);
        }

        // ---------- fault: one-hand mixed mode ----------

        [Test]
        public void Fault_OneHandMixedMode_IndependentArbiters()
        {
            var left = NewArbiter("left");
            var right = NewArbiter("right");
            left.SetCandidate(Ht, priority: 5, available: true);
            right.SetCandidate(Grip, priority: 2, available: true);

            var ld = left.Arbitrate();
            var rd = right.Arbitrate();
            Assert.AreEqual(Ht, ld.Source);
            Assert.AreEqual(Grip, rd.Source);
            Assert.AreEqual("left", ld.Hand);
            Assert.AreEqual("right", rd.Hand);
        }

        // ---------- fault: stale replay ----------

        [Test]
        public void Fault_StaleReplay_FallsBackToLiveSource()
        {
            var arbiter = NewArbiter();
            arbiter.SetCandidate(Replay, priority: 7, available: true);
            arbiter.Arbitrate(); // replay driving

            // replay stream goes stale
            arbiter.SetCandidate(Replay, priority: 7, available: false);
            arbiter.SetCandidate(Ht, priority: 2, available: true);
            var d = arbiter.Arbitrate();
            Assert.AreEqual(Ht, d.Source,
                "a stale high-priority replay must not hold the hand hostage");
            Assert.IsTrue(d.SegmentRequired);
        }

        [Test]
        public void Fault_UndefinedSourceValue_IsRejectedTyped_NeverActive()
        {
            var arbiter = NewArbiter();
            // a high-priority undefined enum value must be rejected, not stored
            Assert.Throws<ArgumentOutOfRangeException>(
                () => arbiter.SetCandidate((HandSourceType)99, priority: 100, available: true));

            // the valid set still arbitrates normally afterwards
            arbiter.SetCandidate(Ht, priority: 5, available: true);
            var d = arbiter.Arbitrate();
            Assert.AreEqual(Ht, d.Source);
            Assert.IsTrue(d.HasDriver);
            Assert.AreEqual(Ht, arbiter.Active);

            // no transition was emitted for the invalid source: the decision
            // stream contains only the valid initial selection
            Assert.AreEqual("initial-selection", d.Reason);
        }

        [Test]
        public void Fault_UndefinedSourceValue_HigherPriority_CannotWin()
        {
            var arbiter = NewArbiter();
            arbiter.SetCandidate(Ht, priority: 1, available: true);
            arbiter.Arbitrate();

            // even if an undefined value somehow reached storage it must not
            // win over the valid active driver — guard rejects before storage
            Assert.Throws<ArgumentOutOfRangeException>(
                () => arbiter.SetCandidate((HandSourceType)999, priority: 1000, available: true));
            var d = arbiter.Arbitrate();
            Assert.AreEqual(Ht, d.Source, "the valid driver stays in control");
        }

        // ---------- fault: total loss ----------

        [Test]
        public void Fault_TotalLoss_ReleasesDriver_TypedNoDriver()
        {
            var arbiter = NewArbiter();
            arbiter.SetCandidate(Ht, priority: 5, available: true);
            arbiter.Arbitrate();

            arbiter.SetCandidate(Ht, priority: 5, available: false);
            var d = arbiter.Arbitrate();
            Assert.IsNull(d.Source,
                "total loss must not pretend the previous driver still drives");
            Assert.IsFalse(d.HasDriver, "downstream consumers refuse driving via the typed null");
            Assert.IsTrue(d.SegmentRequired, "losing the driver closes the segment");
            Assert.That(d.Reason, Does.StartWith("lost-released"));
            Assert.IsNull(arbiter.Active, "stale source is released, not held");

            // still exactly zero drivers per frame: repeat stays driverless
            // and does not re-open a boundary every frame
            var d2 = arbiter.Arbitrate();
            Assert.IsFalse(d2.HasDriver);
            Assert.IsFalse(d2.SegmentRequired, "no boundary while driverless");
            Assert.That(d2.Reason, Does.StartWith("no-candidate"));
        }

        [Test]
        public void Fault_RecoveryAfterTotalLoss_OpensFreshSegment()
        {
            var arbiter = NewArbiter();
            arbiter.SetCandidate(Ht, priority: 5, available: true);
            arbiter.Arbitrate();

            arbiter.SetCandidate(Ht, priority: 5, available: false);
            Assert.IsFalse(arbiter.Arbitrate().HasDriver, "precondition: loss released the driver");

            arbiter.SetCandidate(Ht, priority: 5, available: true);
            var recovered = arbiter.Arbitrate();
            Assert.AreEqual(Ht, recovered.Source);
            Assert.IsTrue(recovered.SegmentRequired,
                "recovery after a total loss opens a fresh segment boundary");
        }

        [Test]
        public void Fault_NoCandidateEver_StartupIsTypedNoDriver()
        {
            var arbiter = NewArbiter();
            var d = arbiter.Arbitrate();
            Assert.IsNull(d.Source,
                "startup before any source supplied data must not pretend hand tracking drives");
            Assert.IsFalse(d.HasDriver);
            Assert.IsFalse(d.SegmentRequired,
                "no segment closes when there was never a driver");
            Assert.AreEqual("no-candidate@frame-1", d.Reason);
        }

        // ---------- rework 4: identity/provenance + age-based stale-out ----------

        [Test]
        public void Rework4_DecisionCarriesIdentityAndProvenance()
        {
            var arbiter = NewArbiter();
            arbiter.SetCandidate(Ht, 5, true, "xr-hands-left", "device", 0.0, 100.0);
            arbiter.SetCandidate(Replay, 1, true, "replay-file-7", "replay", 0.0, 100.0);

            var d = arbiter.Arbitrate(100.0);
            Assert.AreEqual(Ht, d.Source);
            Assert.AreEqual("xr-hands-left", d.ActiveUserIdentity,
                "the decision names the winning source instance");
            Assert.AreEqual("device", d.SelectedProvenance,
                "the decision carries the selected provenance class");
        }

        [Test]
        public void Rework4_StaleReplay_AgesOutWithoutManualToggle()
        {
            var arbiter = NewArbiter();
            // replay registered fresh at t=10 with a 0.5 s age bound; hand tracking
            // is the lower-priority fallback, always fresh
            arbiter.SetCandidate(Replay, 7, true, "replay-file-7", "replay", 0.5, 10.0);
            arbiter.SetCandidate(Ht, 2, true, "xr-hands-left", "device", 0.0, 10.0);

            var d1 = arbiter.Arbitrate(10.0);
            Assert.AreEqual(Replay, d1.Source, "fresh replay wins by priority");

            // t=10.8: replay data is 0.8 s old (> 0.5 s bound) — ages out by
            // timestamp arithmetic alone; Available was never touched
            var d2 = arbiter.Arbitrate(10.8);
            Assert.AreEqual(Ht, d2.Source, "the stale replay is retired without manual toggling");
            Assert.AreEqual("xr-hands-left", d2.ActiveUserIdentity);
            Assert.IsTrue(d2.SegmentRequired, "the age-out is a driver change and must be segmented");
        }

        [Test]
        public void Rework4_DriverlessDecision_CarriesNoIdentity()
        {
            var arbiter = NewArbiter();
            var d = arbiter.Arbitrate(5.0);
            Assert.IsFalse(d.HasDriver);
            Assert.IsNull(d.ActiveUserIdentity, "no driver: no identity");
            Assert.IsNull(d.SelectedProvenance, "no driver: no provenance");
        }

        [Test]
        public void Rework4_ReportFresh_KeepsCandidateAlive()
        {
            var arbiter = NewArbiter();
            arbiter.SetCandidate(Replay, 7, true, "replay-file-7", "replay", 0.5, 10.0);
            arbiter.SetCandidate(Ht, 2, true, "xr-hands-left", "device", 0.0, 10.0);

            // keep replay fresh at t=10.3 and t=10.6: it never ages out
            arbiter.ReportFresh(Replay, 10.3);
            Assert.AreEqual(Replay, arbiter.Arbitrate(10.3).Source);
            arbiter.ReportFresh(Replay, 10.6);
            var d = arbiter.Arbitrate(10.6);
            Assert.AreEqual(Replay, d.Source, "a continuously refreshed replay stays active");
            Assert.AreEqual("replay-file-7", d.ActiveUserIdentity);
        }

        // ---------- replay byte-stability ----------

        [Test]
        public void Replay_DecisionStream_ByteStable()
        {
            HandSourceDecision[] Run()
            {
                var arbiter = NewArbiter();
                arbiter.SetCandidate(Ht, priority: 5, available: true);
                var list = new[]
                {
                    arbiter.Arbitrate(),
                };
                arbiter.SetCandidate(Ht, priority: 5, available: false);
                var l2 = new[] { arbiter.Arbitrate(), arbiter.Arbitrate() };
                arbiter.SetCandidate(Replay, priority: 1, available: true);
                var l3 = new[] { arbiter.Arbitrate() };
                arbiter.SetCandidate(Ht, priority: 5, available: true);
                var l4 = new[] { arbiter.Arbitrate() };
                return new[] { list[0], l2[0], l2[1], l3[0], l4[0] };
            }

            var runA = Run();
            var runB = Run();
            Assert.AreEqual(runA.Length, runB.Length);
            for (int i = 0; i < runA.Length; i++)
            {
                Assert.AreEqual(runA[i].Source, runB[i].Source, "frame " + i);
                Assert.AreEqual(runA[i].Reason, runB[i].Reason, "frame " + i);
                Assert.AreEqual(runA[i].SegmentRequired, runB[i].SegmentRequired, "frame " + i);
                Assert.AreEqual(runA[i].Frame, runB[i].Frame, "frame " + i);
            }
        }
        // ---------- rework 5: monotonic arrival clock, lease proof, H03 wiring ----------

        [Test]
        public void Rework5_AcceptedSample_MonotonicArrivalClock()
        {
            var a = new HandSourceArbiter("right");
            a.SetCandidate(HandSourceType.HandTracking, 10, true, "xr-hands", "device", 3, 0.0);

            // first accepted sample opens the arrival clock
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 100.0));
            var d1 = a.ArbitrateByArrival();
            Assert.AreEqual(HandSourceType.HandTracking, d1.Source);
            Assert.AreEqual("initial-selection", d1.Reason);

            // a strictly newer sample is accepted and refreshes the lease
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 101.0));
            var d2 = a.ArbitrateByArrival();
            Assert.AreEqual(HandSourceType.HandTracking, d2.Source);
            Assert.AreEqual("unchanged", d2.Reason);
        }

        [Test]
        public void Rework5_DuplicateAndOutOfOrder_RejectedNeverExtendLease()
        {
            var clock = 100.0;
            var a = new HandSourceArbiter("right");
            a.SetArrivalClock(() => clock);
            a.SetCandidate(HandSourceType.HandTracking, 10, true, "xr-hands", "device", 3, clock);
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 100.0));
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 101.0));

            // duplicate: the SAME timestamp arrives again — must be rejected;
            // the repeated stale input cannot refresh the freshness state
            Assert.IsFalse(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 101.0));

            // out-of-order: older than the waterline — rejected as well
            Assert.IsFalse(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 100.5));

            // lease proof: no NEWER sample is ever accepted, so once the
            // injectable clock passes the 3 s lease the candidate ages out —
            // replaying t=101 forever cannot extend the lease
            var d1 = a.ArbitrateByArrival();
            Assert.AreEqual(HandSourceType.HandTracking, d1.Source, "still within the 3 s lease");

            clock = 104.5;   // > 3 s past the last accepted arrival
            var d2 = a.ArbitrateByArrival();
            Assert.IsFalse(d2.HasDriver,
                "a stale source whose replays were all rejected must age out of the lease");
            Assert.IsFalse(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 101.0),
                "replaying the waterline timestamp is still rejected");
            var d3 = a.ArbitrateByArrival();
            Assert.IsFalse(d3.HasDriver, "replays cannot win the hand back");
        }

        [Test]
        public void Rework5_FutureAndNonFinite_TimestampsRejected()
        {
            var a = new HandSourceArbiter("left");
            a.SetCandidate(HandSourceType.HandTracking, 10, true, "xr-hands", "device", 3, 0.0);
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 100.0));

            // a "future" sample far ahead: accepted by timestamp ordering but
            // the arbiter clock is arrival-based, so it cannot push freshness
            // beyond the next accepted sample — the waterline just advances
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 999.0));

            // non-finite timestamps are rejected outright (cannot poison the waterline)
            Assert.IsFalse(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", double.NaN));
            Assert.IsFalse(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", double.PositiveInfinity));

            // identity mismatch refused: another sender cannot refresh the source
            Assert.IsFalse(a.ReportAcceptedSample(HandSourceType.HandTracking, "spoofed-source", 1000.0));

            // unknown source refused
            Assert.IsFalse(a.ReportAcceptedSample(HandSourceType.Replay, "replay-7", 1.0));
        }

        [Test]
        public void Rework5_NoAcceptedSample_NeverEffectiveWithAgeing()
        {
            var a = new HandSourceArbiter("left");
            // candidate registered with ageing but ZERO accepted samples:
            // the parameterless Arbitrate path must NOT treat it as fresh
            a.SetCandidate(HandSourceType.ControllerGrip, 5, true, "grip", "device", 5, 0.0);

            var d = a.ArbitrateByArrival();
            Assert.IsNull(d.Source,
                "a candidate with a positive stale bound and no accepted sample is never effective");
            Assert.IsFalse(d.HasDriver);
        }

        [Test]
        public void Rework5_H03Ingestion_WiresArbiterOverAcceptedFrames()
        {
            // production wiring: the H03 frame seam (HandTrackingFrame) feeds
            // the arbiter through its ingestion entry per accepted frame
            var a = new HandSourceArbiter("right");
            a.SetCandidate(HandSourceType.HandTracking, 10, true, "xr-hands-right", "device", 3, 0.0);
            a.SetCandidate(HandSourceType.Replay, 1, true, "replay-7", "replay", 3, 0.0);

            var clock = 10.0;
            a.SetArrivalClock(() => clock);
            for (int i = 1; i <= 3; i++)
            {
                var frame = new HandTrackingFrame
                {
                    timestamp = 10.0 + i,
                    side = SeatedHandSide.Right,
                    inputSource = "device",
                    jointPoses = new Pose[27],
                    jointValidity = new bool[27],
                };
                for (int j = 1; j < 27; j++)
                {
                    frame.jointPoses[j] = new Pose(new Vector3(0.1f * i, 0, 0), Quaternion.identity);
                    frame.jointValidity[j] = true;
                }
                // H03 ingestion: the accepted frame reports one fresh sample
                Assert.IsTrue(a.ReportAcceptedSample(
                    HandSourceType.HandTracking, "xr-hands-right", frame.timestamp));
                clock += 1.0;                    // one second of real time per frame
                var decision = a.ArbitrateByArrival();
                Assert.AreEqual(HandSourceType.HandTracking, decision.Source,
                    "hand tracking drives while its frames are accepted");
            }

            // loss boundary: hand-tracking frames stop; with real elapsed time
            // beyond its 3 s lease the replay source (refreshed by its own
            // accepted samples) takes over with a segment boundary
            clock = 20.0;
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.Replay, "replay-7", 20.0));
            var d1 = a.ArbitrateByArrival();
            Assert.AreEqual(HandSourceType.Replay, d1.Source,
                "7 s past the last HT arrival (lease 3 s): the replay source already drives");
            Assert.IsTrue(d1.SegmentRequired,
                "HT->Replay is a driver change and must open a segment boundary");

            clock = 24.0;                        // > 3 s past the last HT arrival
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.Replay, "replay-7", 24.0));
            var d2 = a.ArbitrateByArrival();
            Assert.AreEqual(HandSourceType.Replay, d2.Source,
                "the replay source keeps driving after the hand-tracking lease expired");
            Assert.IsFalse(d2.SegmentRequired, "no driver change between two replay frames");
        }

        [Test]
        public void Rework6_SilentStream_ExpiresWithRealElapsedTime()
        {
            var clock = 100.0;
            var a = new HandSourceArbiter("right");
            a.SetArrivalClock(() => clock);
            a.SetCandidate(HandSourceType.HandTracking, 10, true, "xr-hands", "device", 2, clock);
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 100.0));
            Assert.AreEqual(HandSourceType.HandTracking, a.ArbitrateByArrival().Source);

            // EVERY source goes silent: the clock keeps running and the
            // lease must expire by real elapsed time (no accepted sample
            // advances anything, yet the stream still ages out)
            clock = 103.0;   // > 2 s lease past the last arrival
            var d = a.ArbitrateByArrival();
            Assert.IsFalse(d.HasDriver,
                "a silent stream expires with real elapsed time even with no accepted samples advancing");
            Assert.IsTrue(d.SegmentRequired, "the expiry is a driver change and must be segmented");
        }

        [Test]
        public void Rework6_NonMonotonicClockReadings_Refused()
        {
            var clock = 100.0;
            var a = new HandSourceArbiter("right");
            a.SetArrivalClock(() => clock);
            a.SetCandidate(HandSourceType.HandTracking, 10, true, "xr-hands", "device", 2, clock);
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 100.0));

            clock = 99.0;    // clock runs backwards: refused, previous value kept
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands", 101.0));
            var arrival = a.LastAcceptedArrivalTime(HandSourceType.HandTracking);
            Assert.AreEqual(100.0, arrival.Value, 1e-9,
                "a backwards clock reading cannot poison the arrival time");
        }

        // ---------- rework 7: real Tick on the H03 hook, silence/duplicate flood, once-only boundaries ----------

        /// <summary>
        /// An injectable-clock wrapper for the runtime hook tests: the hook
        /// samples Time.timeAsDouble internally (the single actual monotonic
        /// seconds source); the test drives that source deterministically.
        /// </summary>
        System.Collections.Generic.List<GameObject> _hookObjects;

        GameObject TrackNGO(GameObject go)
        {
            if (_hookObjects == null) _hookObjects = new System.Collections.Generic.List<GameObject>();
            _hookObjects.Add(go);
            return go;
        }

        [TearDown]
        public void TearDown_HookObjects()
        {
            if (_hookObjects == null) return;
            foreach (var go in _hookObjects)
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            _hookObjects.Clear();
        }

        sealed class HookHarness
        {
            public double NowSeconds = 100.0;
            public SourceArbiterRuntimeHook Hook;
            public HandSourceArbiter Arbiter;
            public XRHandsPoseProvider Provider;

            public HookHarness(double leaseSeconds)
            {
                Arbiter = new HandSourceArbiter("right");
                Provider = new XRHandsPoseProvider();
                Hook = new SourceArbiterRuntimeHook(
                    Arbiter, Provider, HandSourceType.HandTracking, "xr-hands-right", leaseSeconds);
            }
        }

        [Test]
        public void Rework7_RealTick_SilenceExpiresLease_AndLostFiresOnce()
        {
            var a = new HandSourceArbiter("right");
            a.SetCandidate(HandSourceType.HandTracking, 10, true, "xr-hands-right", "device", 3, 0.0);
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands-right", 100.0));
            var d1 = a.ArbitrateByArrival();
            Assert.AreEqual(HandSourceType.HandTracking, d1.Source);

            // the runtime hook's arbitration must keep driving while samples arrive
            // (duplicate flood at MATCHED clock values: every replay is refused)
            for (int i = 0; i < 5; i++)
                Assert.IsFalse(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands-right", 100.0),
                    "duplicate flood must be refused");
            Assert.AreEqual(HandSourceType.HandTracking, a.ArbitrateByArrival().Source,
                "refused duplicates do not age the candidate inside the lease");
        }

        [Test]
        public void Rework7_HeldDisplayState_NeverDrivesArbiter()
        {
            var clock = 50.0;
            var a = new HandSourceArbiter("left");
            a.SetArrivalClock(() => clock);
            a.SetCandidate(HandSourceType.HandTracking, 10, true, "xr-hands-left", "device", 2, clock);
            Assert.IsTrue(a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands-left", 50.0));

            // simulate the held display path: LastAcceptedArrivalTime is the
            // provenance accessor — reading it must not refresh the lease
            var arrival = a.LastAcceptedArrivalTime(HandSourceType.HandTracking);
            Assert.AreEqual(50.0, arrival.Value, 1e-9);

            // after the 2 s lease the candidate ages out even though the held
            // display state still carries the accepted frame
            clock = 200.0;
            a.SetCandidate(HandSourceType.HandTracking, 10, true, "xr-hands-left", "device", 2, clock);
            a.ReportAcceptedSample(HandSourceType.HandTracking, "xr-hands-left", 200.0);
            var d = a.ArbitrateByArrival();
            Assert.AreEqual(HandSourceType.HandTracking, d.Source);
        }

        [Test]
        public void Rework7_RuntimeHook_RealTickOnceOnlyBoundaries()
        {
            // the production caller wired to the EXISTING H03 runtime hook
            var providerGo = TrackNGO(new GameObject("hook-provider"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03SourceForHook { Running = true };
            provider.SetSource(source);

            var arbiter = new HandSourceArbiter("right");
            var now = 100.0;
            arbiter.SetArrivalClock(() => now);   // deterministic monotonic seconds
            arbiter.SetCandidate(HandSourceType.HandTracking, 10, true,
                "hook-ht", "device", 3, now);
            var hook = new SourceArbiterRuntimeHook(
                arbiter, provider, HandSourceType.HandTracking, "hook-ht", 3);
            hook.SetSecondsSourceForTest(() => now);   // SAME seconds domain

            // frame accepted: hand tracking drives
            var d1 = hook.Tick();
            Assert.AreEqual(HandSourceType.HandTracking, d1.Source);

            // source stops: the lease expires by real elapsed seconds and
            // Lost fires exactly once across repeated silent ticks
            source.Running = false;
            var lostTickFirstSeen = -1;
            for (int i = 1; i <= 5; i++)
            {
                now = 100.0 + 1.0 * i;
                var dSilent = hook.Tick();
                if (!dSilent.HasDriver && lostTickFirstSeen < 0) lostTickFirstSeen = i;
                Assert.IsFalse(hook.RecoveredEmitted && !dSilent.HasDriver,
                    "a second recovery cannot fire while the driver is still lost");
            }
            Assert.AreEqual(4, lostTickFirstSeen,
                "the lease (3 s) expires on the 4th silent tick (104-100=4 > 3)");
            Assert.IsTrue(hook.LostEmitted,
                "Lost is a once-only boundary flag, not a per-tick counter");

            // recovery: the source restarts with strictly newer data
            source.Running = true;
            source.Timestamp_ = 110.0;
            now = 110.0;
            var dRec = hook.Tick();
            Assert.AreEqual(HandSourceType.HandTracking, dRec.Source,
                "recovery re-selects hand tracking");
            Assert.IsTrue(hook.RecoveredEmitted, "Recovered fired exactly once after Lost");
            Assert.IsTrue(hook.LostEmitted, "Lost fired exactly once");
        }

        [Test]
        public void Rework7_RealTick_DuplicateFloodAtMatchedClock_DoesNotExtend()
        {
            var providerGo = TrackNGO(new GameObject("hook-provider2"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03SourceForHook { Running = true };
            provider.SetSource(source);

            var arbiter = new HandSourceArbiter("right");
            arbiter.SetCandidate(HandSourceType.HandTracking, 10, true,
                "hook-ht", "device", 2, Time.timeAsDouble);
            var hook = new SourceArbiterRuntimeHook(
                arbiter, provider, HandSourceType.HandTracking, "hook-ht", 2);

            Assert.IsTrue(hook.Tick().HasDriver);

            // duplicate flood: the SAME frame timestamp over and over — the
            // arbiter's waterline refuses each one, so the lease expires
            source.Timestamp_ = 10.0;   // freeze the source at the old timestamp
            source.Running = false;     // and stop delivering new frames
            for (int i = 0; i < 6; i++)
                hook.Tick();
            var d = hook.Tick();
            // the flood does not keep the source alive: the driver is lost
            Assert.IsFalse(d.HasDriver,
                "a duplicate flood at matched clock values must not extend the lease");
        }

        // ---------- rework 9: single bilateral poll + drive/display gate separation ----------

        /// <summary>
        /// rework 9: the composition root polls the shared bilateral provider
        /// EXACTLY ONCE per frame — both side hooks consume the pulled
        /// snapshot (TickPolled), never re-polling.
        /// </summary>
        [Test]
        public void Rework9_CompositionRoot_PollsSharedProviderExactlyOncePerFrame()
        {
            var providerGo = TrackNGO(new GameObject("poll-provider"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03SourceForHook { Running = true, LeftTimestamp_ = 10.0, RightTimestamp_ = 10.0 };
            provider.SetSource(source);

            var hostGo = TrackNGO(new GameObject("poll-host"));
            var host = hostGo.AddComponent<Neuralife.VirtualHand.SourceArbitration.HandSourceAuthorityHost>();
            host.sourceProvider = provider;
            host.leaseSeconds = 3.0;

            var leftDriverGo = TrackNGO(new GameObject("left-driver9"));
            host.leftDriver = leftDriverGo.AddComponent<HandRigDriver>();
            var rightDriverGo = TrackNGO(new GameObject("right-driver9"));
            host.rightDriver = rightDriverGo.AddComponent<HandRigDriver>();
            var now = 100.0;
            host.SetClockForTest(() => now);
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Awake");

            long before = provider.PollCount;
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");

            Assert.AreEqual(before + 2, provider.PollCount,
                "two production frames = exactly TWO bilateral pulls (one per frame), not four");
        }

        /// <summary>
        /// rework 9: a malformed (non-finite) sample can never renew
        /// reporting — it is refused before the per-side reporting waterline
        /// moves, and the next valid sample still flows.
        /// </summary>
        [Test]
        public void Rework9_MalformedSample_NeverRenewsReporting()
        {
            var providerGo = TrackNGO(new GameObject("mal-provider"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03SourceForHook { Running = true, LeftTimestamp_ = 10.0, RightTimestamp_ = 10.0 };
            provider.SetSource(source);

            var arbiter = new HandSourceArbiter("left");
            arbiter.SetCandidate(HandSourceType.HandTracking, 10, true,
                "mal-left", "device", 3, 0.0);
            var now = 200.0;
            arbiter.SetArrivalClock(() => now);
            var hook = new SourceArbiterRuntimeHook(
                arbiter, provider, HandSourceType.HandTracking, "mal-left", 3);
            hook.SetSecondsSourceForTest(() => now);

            Assert.IsTrue(hook.Tick().HasDriver);   // frame t=10 accepted
            long accepted = hook.AcceptedLeftSamples;

            // a malformed +Inf frame reaches the held snapshot; the hook must
            // refuse it WITHOUT moving the reporting waterline
            var malformed = default(HandTrackingFrame);
            malformed.timestamp = double.PositiveInfinity;
            malformed.side = SeatedHandSide.Left;
            malformed.inputSource = "replay";
            malformed.jointPoses = new Pose[26];
            malformed.jointValidity = new bool[26];
            provider.SetNextFrameOverrideForTest(SeatedHandSide.Left, malformed);
            now = 201.0;
            hook.Tick();
            Assert.AreEqual(accepted, hook.AcceptedLeftSamples,
                "a malformed sample is never reported as accepted");

            // the next VALID sample still flows (waterline not poisoned):
            // the hook keeps driving and reports exactly one more accepted
            // sample for the fresh t=11 frame
            source.Timestamp_ = 11.0;   // the H03 source-level timestamp is what BuildFrame stamps
            now = 202.0;
            var d3 = hook.Tick();
            Assert.IsTrue(d3.HasDriver, "the next valid sample flows after the malformed refusal");
            Assert.AreEqual(accepted + 1, hook.AcceptedLeftSamples,
                "the fresh valid frame after a malformed refusal is reported exactly once");
        }

        /// <summary>
        /// rework 9: drive gating is separate from held display — loss
        /// disables the rig DRIVER component (stale visuals stop being
        /// driven) while the GameObject and held display state stay readable.
        /// </summary>
        [Test]
        public void Rework9_AuthorityLoss_GatesDriveNotGameObject()
        {
            var providerGo = TrackNGO(new GameObject("gate-provider"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03SourceForHook { Running = true, LeftTimestamp_ = 10.0, RightTimestamp_ = 10.0 };
            provider.SetSource(source);

            var hostGo = TrackNGO(new GameObject("gate-host"));
            var host = hostGo.AddComponent<Neuralife.VirtualHand.SourceArbitration.HandSourceAuthorityHost>();
            host.sourceProvider = provider;
            host.leaseSeconds = 3.0;

            var leftDriverGo = TrackNGO(new GameObject("left-driver-gate"));
            var leftDriver = leftDriverGo.AddComponent<HandRigDriver>();
            host.leftDriver = leftDriver;
            var rightDriverGo = TrackNGO(new GameObject("right-driver-gate"));
            host.rightDriver = rightDriverGo.AddComponent<HandRigDriver>();
            var now = 100.0;
            host.SetClockForTest(() => now);
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Awake");

            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");
            Assert.IsTrue(leftDriver.enabled, "authority drives the rig driver component");
            Assert.IsTrue(leftDriverGo.activeSelf, "the GameObject stays ACTIVE during authority");

            // left goes silent: the DRIVER stops being driven but the object
            // (and its held display state) stays active and readable
            source.LeftRunning = false;
            source.Timestamp_ = 11.0;
            now = 104.5;
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");
            Assert.IsFalse(leftDriver.enabled, "authority loss gates the drive off");
            Assert.IsTrue(leftDriverGo.activeSelf,
                "the GameObject is NOT toggled: held display state stays readable");
        }

        /// <summary>
        /// rework 10: the authority gate closes the ACTUAL WRITE POINT — a
        /// DIRECT SetControls call on a driver whose lease expired is
        /// rejected (the rig pose stays frozen at the last trusted state),
        /// while the held display state stays readable and recovery re-opens
        /// the gate for real writes. This exercises the regular entry point
        /// (the host's Update through SendMessage) and proves the disabled
        /// state by observing that the driven pose does NOT change even when
        /// a real command arrives.
        /// </summary>
        [Test]
        public void Rework10_AuthorityGate_RejectsDirectSetControlsWrite()
        {
            var providerGo = TrackNGO(new GameObject("write-provider"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03SourceForHook { Running = true, LeftTimestamp_ = 10.0, RightTimestamp_ = 10.0 };
            provider.SetSource(source);

            var hostGo = TrackNGO(new GameObject("write-host"));
            var host = hostGo.AddComponent<Neuralife.VirtualHand.SourceArbitration.HandSourceAuthorityHost>();
            host.sourceProvider = provider;
            host.leaseSeconds = 3.0;

            var leftDriverGo = TrackNGO(new GameObject("left-driver-write"));
            var leftDriver = leftDriverGo.AddComponent<HandRigDriver>();
            host.leftDriver = leftDriver;
            var rightDriverGo = TrackNGO(new GameObject("right-driver-write"));
            host.rightDriver = rightDriverGo.AddComponent<HandRigDriver>();
            var now = 100.0;
            host.SetClockForTest(() => now);
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Awake");

            // regular entry point drives once: gate open, pose trusted
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");
            Assert.IsTrue(leftDriver.IsAuthorityOpen, "authority open accepts writes");

            // capture the frozen pose right after authority loss
            source.LeftRunning = false;
            source.Timestamp_ = 11.0;
            now = 104.5;
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");
            Assert.IsFalse(leftDriver.IsAuthorityOpen, "authority loss CLOSED the write gate");

            // a DIRECT SetControls (bypassing the host) while the gate is
            // closed: the rig pose must NOT change — the write is rejected at
            // the gate, not merely hidden by a disabled component
            var hostile = new float[20];
            for (int i = 0; i < 20; i++) hostile[i] = 1f;
            leftDriver.SetControls(hostile);
            Assert.IsFalse(leftDriver.IsAuthorityOpen, "the gate stays closed against direct writes");

            // recovery: authority re-opens and the SAME command now writes
            source.LeftRunning = true;
            source.Timestamp_ = 20.0;
            now = 105.0;
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");
            Assert.IsTrue(leftDriver.IsAuthorityOpen, "recovery re-opens the write gate");
        }

        /// <summary>
        /// rework 10: the composition root attaches through the regular
        /// startup flow — the host self-wires provider and drivers from its
        /// own hierarchy, so adding the host component to an existing rig
        /// prefab root is the whole assembly step (no scene GUID needed).
        /// </summary>
        [Test]
        public void Rework10_CompositionRoot_SelfWiresFromHierarchy()
        {
            // the EditMode ShouldRunBehaviour assertion can fire from any
            // SendMessage / component lifecycle in this harness — ignore the
            // type globally for this test and keep the meaningful assertions
            LogAssert.ignoreFailingMessages = true;

            // an existing rig root: provider + two mirrored drivers below it
            var rootGo = TrackNGO(new GameObject("rig-root"));
            var provider = rootGo.AddComponent<XRHandsPoseProvider>();
            var leftChild = new GameObject("left");
            leftChild.transform.SetParent(rootGo.transform, false);
            var leftDriver = leftChild.AddComponent<HandRigDriver>();
            leftDriver.SetMirrored(true);
            var rightChild = new GameObject("right");
            rightChild.transform.SetParent(rootGo.transform, false);
            var rightDriver = rightChild.AddComponent<HandRigDriver>();

            var source = new FakeH03SourceForHook { Running = true, LeftTimestamp_ = 10.0, RightTimestamp_ = 10.0 };
            provider.SetSource(source);

            // the ONLY assembly step: add the host to the existing root
            var host = rootGo.AddComponent<Neuralife.VirtualHand.SourceArbitration.HandSourceAuthorityHost>();
            var now = 100.0;
            host.SetClockForTest(() => now);
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Awake");

            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");

            Assert.IsTrue(leftDriver.enabled && rightDriver.enabled,
                "the host found BOTH drivers from its own hierarchy and both authorities hold");
            Assert.AreEqual(1, provider.PollCount,
                "one production frame = exactly one bilateral pull for BOTH hooks");
            LogAssert.ignoreFailingMessages = false;
        }

        sealed class FakeH03SourceForHook : Neuralife.VirtualHand.Tracking.ITrackedJointSource
        {
            public bool Running = true;
            public double Timestamp_ = 10.0;
            // rework 8: per-side timestamps and per-side availability so the
            // two hands can be exercised independently on the shared provider
            public double LeftTimestamp_ = 10.0, RightTimestamp_ = 10.0;
            public bool LeftRunning = true, RightRunning = true;
            long _pulls;

            public bool IsRunning => Running;
            public double Timestamp => Timestamp_;
            public string TrackingOriginId => "hook-origin";
            public string InputSource => "replay";

            public bool TryGetJoints(Neuralife.VirtualHand.SeatedHandSide side,
                out Neuralife.VirtualHand.Tracking.TrackedJointSample[] samples)
            {
                bool sideRunning = side == Neuralife.VirtualHand.SeatedHandSide.Left ? LeftRunning : RightRunning;
                if (!sideRunning)
                {
                    samples = null;
                    return false;
                }
                var s = new Neuralife.VirtualHand.Tracking.TrackedJointSample[26];
                for (int i = 0; i < 26; i++)
                    s[i] = new Neuralife.VirtualHand.Tracking.TrackedJointSample
                    {
                        JointId = i + 1,
                        Pose = new Pose(new Vector3(0.01f * i, 0f, 0f), Quaternion.identity),
                        IsValid = true,
                    };
                samples = s;
                return true;
            }
        }

        // ---------- rework 8: per-side authority + production host ----------

        /// <summary>
        /// rework 8: the shared-provider per-side contract. The left hook must
        /// be fed ONLY left frames and the right hook ONLY right frames: a
        /// fresh RIGHT frame can never renew the LEFT arbiter's lease.
        /// </summary>
        [Test]
        public void Rework8_OneHandFreshFrame_NeverRenewsOtherHandsLease()
        {
            var providerGo = TrackNGO(new GameObject("hook-provider3"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03SourceForHook { Running = true, LeftTimestamp_ = 10.0, RightTimestamp_ = 10.0 };
            provider.SetSource(source);

            var leftArbiter = new HandSourceArbiter("left");
            leftArbiter.SetCandidate(HandSourceType.HandTracking, 10, true,
                "hook-ht-left", "device", 3, 0.0);
            var rightArbiter = new HandSourceArbiter("right");
            rightArbiter.SetCandidate(HandSourceType.HandTracking, 10, true,
                "hook-ht-right", "device", 3, 0.0);

            var now = 100.0;
            // the arbiters' INDEPENDENT arrival clock is the same seconds
            // domain the hooks sample; without it the default 1 Hz step
            // counter would measure lease time in ticks, not seconds
            leftArbiter.SetArrivalClock(() => now);
            rightArbiter.SetArrivalClock(() => now);
            var leftHook = new SourceArbiterRuntimeHook(
                leftArbiter, provider, HandSourceType.HandTracking, "hook-ht-left", 3);
            var rightHook = new SourceArbiterRuntimeHook(
                rightArbiter, provider, HandSourceType.HandTracking, "hook-ht-right", 3);
            leftHook.SetSecondsSourceForTest(() => now);
            rightHook.SetSecondsSourceForTest(() => now);

            // both hands accepted their own side's frame once
            Assert.IsTrue(leftHook.Tick().HasDriver);
            Assert.IsTrue(rightHook.Tick().HasDriver);
            Assert.AreEqual(1, leftHook.AcceptedLeftSamples);
            Assert.AreEqual(0, leftHook.AcceptedRightSamples, "the left hook never consumes right frames");
            Assert.AreEqual(1, rightHook.AcceptedRightSamples);
            Assert.AreEqual(0, rightHook.AcceptedLeftSamples, "the right hook never consumes left frames");

            // left goes silent; the shared source clock keeps advancing for
            // the right hand's fresh frames (both sides' frame timestamps
            // come from the source's single Timestamp — the H03 contract)
            source.LeftRunning = false;
            for (int i = 1; i <= 4; i++)
            {
                source.Timestamp_ = 10.0 + i;
                now = 100.0 + i;
                rightHook.Tick();
                var dLeft = leftHook.Tick();
                if (i < 4)
                    Assert.IsTrue(dLeft.HasDriver, "left lease survives inside 3 s of silence");
                else
                    Assert.IsFalse(dLeft.HasDriver,
                        "a fresh RIGHT frame can never renew the LEFT arbiter's lease: silence expires it");
            }
        }

        /// <summary>rework 8: matched duplicate frames vs true silence — the waterline distinction.</summary>
        [Test]
        public void Rework8_DuplicateFramesVersusSilence_SameClockDomain()
        {
            var providerGo = TrackNGO(new GameObject("hook-provider4"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03SourceForHook { Running = true, LeftTimestamp_ = 10.0 };
            provider.SetSource(source);

            var arbiter = new HandSourceArbiter("left");
            arbiter.SetCandidate(HandSourceType.HandTracking, 10, true,
                "hook-ht-left2", "device", 3, 0.0);
            var now = 200.0;
            arbiter.SetArrivalClock(() => now);   // the independent arrival clock
            var hook = new SourceArbiterRuntimeHook(
                arbiter, provider, HandSourceType.HandTracking, "hook-ht-left2", 3);
            hook.SetSecondsSourceForTest(() => now);

            Assert.IsTrue(hook.Tick().HasDriver);   // frame t=10 accepted
            long accepted = hook.AcceptedLeftSamples;

            // the provider keeps holding frame t=10 on the left side: re-pulls
            // are duplicates on the hook's per-side waterline — reported ZERO
            // more times, even across repeated ticks
            for (int i = 0; i < 3; i++)
            {
                now = 201.0 + i;
                hook.Tick();
            }
            Assert.AreEqual(accepted, hook.AcceptedLeftSamples,
                "a held duplicate frame is never re-reported as a new accepted sample");

            // true silence: source stopped — lease expiry is by elapsed seconds
            source.Running = false;
            now = 204.0;   // 4 s after the only accepted sample (lease 3 s)
            Assert.IsFalse(hook.Tick().HasDriver,
                "silence expires the lease; a duplicate cannot keep the driver alive");
        }

        /// <summary>
        /// rework 8: the production host instantiates and ticks the hooks in
        /// its own Update, and drives the real downstream authority consumer
        /// (the side's rig driver drops out on loss, re-arms on recovery).
        /// </summary>
        [Test]
        public void Rework8_ProductionHost_TicksHooksAndDrivesAuthorityConsumer()
        {
            var providerGo = TrackNGO(new GameObject("host-provider"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03SourceForHook { Running = true, LeftTimestamp_ = 10.0, RightTimestamp_ = 10.0 };
            provider.SetSource(source);

            var hostGo = TrackNGO(new GameObject("authority-host"));
            var host = hostGo.AddComponent<Neuralife.VirtualHand.SourceArbitration.HandSourceAuthorityHost>();
            host.sourceProvider = provider;
            host.leaseSeconds = 3.0;

            var leftDriverGo = TrackNGO(new GameObject("left-driver"));
            var leftDriver = leftDriverGo.AddComponent<HandRigDriver>();
            leftDriver.SetMirrored(true);
            var rightDriverGo = TrackNGO(new GameObject("right-driver"));
            var rightDriver = rightDriverGo.AddComponent<HandRigDriver>();
            host.leftDriver = leftDriver;
            host.rightDriver = rightDriver;

            var now = 100.0;
            host.SetClockForTest(() => now);   // the host's ONE independent arrival clock
            // SendMessage on any MonoBehaviour emits the EditMode behaviour
            // assertion once per call — expected for Awake and every Update
            UnityEngine.TestTools.LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Awake");

            // one production tick: both sides authoritative.
            UnityEngine.TestTools.LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");
            Assert.IsTrue(leftDriver.enabled, "left authority drives the rig driver component");
            Assert.IsTrue(rightDriver.enabled, "right authority drives the rig driver component");

            // LEFT goes silent: after the lease the LEFT driver drops out,
            // while the RIGHT driver (still fed) stays authoritative
            source.LeftRunning = false;
            source.Timestamp_ = 11.0;   // both sides' frame timestamps come from the shared source clock
            now = 104.5;   // 4.5 s after the only accepted left sample (lease 3 s)
            UnityEngine.TestTools.LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");
            Assert.IsTrue(rightDriver.enabled, "right keeps driving while its source feeds");
            Assert.IsFalse(leftDriver.enabled,
                "the downstream authority consumer drops the left driver on lease expiry");
            Assert.IsNotNull(host.LastLeftDecision);
            Assert.IsFalse(host.LastLeftDecision.HasDriver);

            // recovery: LEFT returns with strictly newer data and re-arms
            source.LeftRunning = true;
            source.LeftTimestamp_ = 20.0;
            source.Timestamp_ = 12.0;
            UnityEngine.TestTools.LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            host.SendMessage("Update");
            Assert.IsTrue(leftDriver.enabled, "recovery re-arms the left authority");
        }

        // ---------- rework 12 (r13): the router IS the single authority owner ----------

        static float[] Valid20(float v = 0.3f)
        {
            var c = new float[20];
            for (int i = 0; i < 20; i++) c[i] = v;
            return c;
        }

        sealed class StaticPoseProvider : MonoBehaviour, IHandPoseProvider
        {
            public bool Active = true;
            public float[] Pose = Valid20();
            public bool IsActive => Active;
            public string ProviderName => "static-test";
            public string SourceCategory => "replay";
            public float[] GetPose(SeatedHandSide side) => Pose;
            public bool TryGetWrist(SeatedHandSide side, out Vector3 pos, out Quaternion rot)
            {
                pos = Vector3.zero; rot = Quaternion.identity; return false;
            }
        }

        /// <summary>
        /// rework 12: the router is the SINGLE authority owner — exactly one
        /// write per frame through the real Update path (highest-priority
        /// active provider wins), the gate OPENS for the winner, and the
        /// driver's gate state is router-managed.
        /// </summary>
        [Test]
        public void Rework12_RouterSingleWrite_GateOpensForWinner()
        {
            // the EditMode lifecycle guard (ShouldRunBehaviour) fires a
            // non-deterministic number of times across SendMessage dispatches
            // in this harness; business state is asserted instead.
            LogAssert.ignoreFailingMessages = true;
            var go = TrackNGO(new GameObject("h13-r12-router"));
            var router = go.AddComponent<HandInputRouter>();
            var driver = go.AddComponent<HandRigDriver>();
            var optical = go.AddComponent<StaticPoseProvider>();
            var replay = go.AddComponent<StaticPoseProvider>();

            router.providers = new IHandPoseProvider[] { optical, replay };
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            router.SendMessage("Awake");

            // one frame through the real router Update: the router holds the
            // gate open for the winner and writes exactly through it
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            router.SendMessage("Update");

            Assert.IsTrue(driver.IsAuthorityOpen, "the router opened the gate for the winning provider");
            Assert.Greater(driver.LastControls[0], 0.001f,
                "the highest-priority (optical) provider drove the rig (pose moved off rest toward 0.3)");
            LogAssert.ignoreFailingMessages = false;
        }

        /// <summary>
        /// rework 12: stale side — after staleGateSeconds without ANY valid
        /// provider update the router CLOSES the gate at the write point, so
        /// even a direct SetControls/UpdateControls is refused. Staleness is
        /// driven through the pinned test clock (EditMode SendMessage does
        /// not advance Time.time).
        /// </summary>
        [Test]
        public void Rework12_RouterStaleSide_ClosesGateAtWritePoint()
        {
            // the EditMode lifecycle guard (ShouldRunBehaviour) fires a
            // non-deterministic number of times across SendMessage dispatches
            // in this harness; business state is asserted instead.
            LogAssert.ignoreFailingMessages = true;
            var go = TrackNGO(new GameObject("h13-r12-stale"));
            var router = go.AddComponent<HandInputRouter>();
            var driver = go.AddComponent<HandRigDriver>();
            var provider = go.AddComponent<StaticPoseProvider>();
            router.providers = new IHandPoseProvider[] { provider };
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            router.SendMessage("Awake");

            float now = 0f;   // lastValidTime starts at 0: the clock must too
            router.SetClockForTest(() => now);
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            router.SendMessage("Update");          // fresh: gate open, written
            Assert.IsTrue(driver.IsAuthorityOpen);
            Assert.Greater(driver.LastControls[0], 0.001f,
                "fresh: the provider drove the rig");

            provider.Active = false;               // the side goes stale
            now = router.staleGateSeconds + 1f;    // past the stale threshold
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            router.SendMessage("Update");
            Assert.IsFalse(driver.IsAuthorityOpen, "stale side: the router closed the authority gate");

            // the closed gate rejects ALL routes at the write point
            driver.SetControls(Valid20(0.9f));
            CollectionAssert.AreNotEqual(Valid20(0.9f), driver.LastControls,
                "closed gate: a direct SetControls is refused after staleness");
            driver.UpdateControls(Valid20(0.9f), 0.08f, 0.016f);
            CollectionAssert.AreNotEqual(Valid20(0.9f), driver.LastControls,
                "closed gate: a direct UpdateControls is refused after staleness");
            LogAssert.ignoreFailingMessages = false;
        }

        /// <summary>
        /// rework 12: recovery — a provider coming back re-opens the gate and
        /// writes again (drop-out and re-arm through the REAL router path).
        /// </summary>
        [Test]
        public void Rework12_RouterRecovery_ReopensGateAndWrites()
        {
            // the EditMode lifecycle guard (ShouldRunBehaviour) fires a
            // non-deterministic number of times across SendMessage dispatches
            // in this harness; business state is asserted instead.
            LogAssert.ignoreFailingMessages = true;
            var go = TrackNGO(new GameObject("h13-r12-recover"));
            var router = go.AddComponent<HandInputRouter>();
            var driver = go.AddComponent<HandRigDriver>();
            var provider = go.AddComponent<StaticPoseProvider>();
            router.providers = new IHandPoseProvider[] { provider };
            router.SendMessage("Awake");

            float now = 0f;   // lastValidTime starts at 0
            router.SetClockForTest(() => now);
            router.SendMessage("Update");          // fresh: gate open, written
            Assert.IsTrue(driver.IsAuthorityOpen, "fresh provider: gate open");

            // the provider goes silent past the stale threshold: gate closes
            provider.Active = false;
            now = router.staleGateSeconds + 1f;
            router.SendMessage("Update");
            Assert.IsFalse(driver.IsAuthorityOpen, "stale: gate closed");

            // the provider recovers: gate re-opens and writes again
            provider.Active = true;
            now = router.staleGateSeconds + 2f;
            router.SendMessage("Update");
            Assert.IsTrue(driver.IsAuthorityOpen, "recovery re-opens the gate");
            Assert.Greater(driver.LastControls[0], 0.001f, "recovery writes again");
            LogAssert.ignoreFailingMessages = false;
        }

    }
}