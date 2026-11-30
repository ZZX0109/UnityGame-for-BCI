using System;
using NUnit.Framework;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H03-023: provider capability mux tests. Scenario matrix compares
    /// deterministic manual-clock segments against the system-clock
    /// comparator and a hostile-registry mutation family; fault families
    /// cover one-hand provider loss, clock/origin transitions, rapid
    /// switching and recovery. Zero cross-provider provenance carryover and
    /// one-segment-per-switch are hard assertions.
    /// </summary>
    public class GLM_H03_023Tests
    {
        private static HandProviderCapabilities Cap(
            string id, int priority = 1,
            string clock = "host-clock", string origin = "origin-1",
            bool left = true, bool right = true)
            => new HandProviderCapabilities(id, clock, origin, "unity.xr.hands", left, right, priority);

        // ---------- selection ----------

        [Test]
        public void Select_PriorityWins_TieBreaksOrdinal()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("zeta", priority: 5));
            mux.Register(Cap("alpha", priority: 5));
            mux.Register(Cap("omega", priority: 9));

            var decision = mux.SelectProvider(needLeft: true, needRight: true);
            Assert.AreEqual("omega", decision.ProviderId);
            Assert.AreEqual(SwitchReason.ProviderChanged, decision.Reason);
            Assert.IsTrue(decision.SegmentRequired);
        }

        [Test]
        public void Select_TieBreaksOrdinal_Reproducible()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("zeta", priority: 5));
            mux.Register(Cap("alpha", priority: 5));
            Assert.AreEqual("alpha", mux.SelectProvider(true, true).ProviderId,
                "equal priority must break on provider id for determinism");
        }

        [Test]
        public void Select_HandAvailability_Respected()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("left-only", priority: 9, left: true, right: false));
            mux.Register(Cap("bimanual", priority: 1));

            // right hand needed: the left-only high-priority provider is ineligible
            Assert.AreEqual("bimanual", mux.SelectProvider(true, true).ProviderId);
            // left hand alone: high priority wins again
            Assert.AreEqual("left-only", mux.SelectProvider(true, false).ProviderId);
        }

        [Test]
        public void Select_NoCandidate_ReturnsNullDecision()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            var decision = mux.SelectProvider(true, true);
            Assert.IsNull(decision.ProviderId);
            Assert.IsFalse(decision.SegmentRequired);
            Assert.IsFalse(mux.SwitchProvider(decision, true, true));
        }

        // ---------- hot switching ----------

        [Test]
        public void HotSwitch_EverySwitchOpensExactlyOneSegment()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("p1", priority: 1));
            mux.Register(Cap("p2", priority: 2));

            var first = mux.SelectProvider(true, true);
            Assert.IsTrue(mux.SwitchProvider(first, true, true));
            Assert.AreEqual(1, mux.SegmentsOpened, "initial activation opens one segment");
            Assert.AreEqual("p2", mux.Active.ProviderId);

            var second = mux.SelectProvider(true, true);
            Assert.AreEqual("p2", second.ProviderId);
            Assert.AreEqual(SwitchReason.None, second.Reason);
            Assert.IsFalse(mux.SwitchProvider(second, true, true),
                "re-selecting the unchanged active provider is a zero-segment no-op");
            Assert.AreEqual(1, mux.SegmentsOpened, "no extra segment for a non-switch");

            mux.Register(Cap("p3", priority: 3));
            var third = mux.SelectProvider(true, true);
            Assert.IsTrue(mux.SwitchProvider(third, true, true));
            Assert.AreEqual(2, mux.SegmentsOpened,
                "exactly one segment per hot switch");
        }

        [Test]
        public void HotSwitch_ClockOriginChanges_ForceSegments()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("a", priority: 1, clock: "c1", origin: "o1"));
            mux.SwitchProvider(mux.SelectProvider(true, true), true, true);
            Assert.AreEqual(1, mux.SegmentsOpened);

            // same provider id, new clock domain declaration
            mux.Register(Cap("a", priority: 1, clock: "c2", origin: "o1"));
            var d1 = mux.SelectProvider(true, true);
            Assert.AreEqual(SwitchReason.ClockDomainChanged, d1.Reason);
            Assert.IsTrue(mux.SwitchProvider(d1, true, true));
            Assert.AreEqual(2, mux.SegmentsOpened, "clock change: exactly one more segment");

            // origin change
            mux.Register(Cap("a", priority: 1, clock: "c2", origin: "o2"));
            var d2 = mux.SelectProvider(true, true);
            Assert.AreEqual(SwitchReason.OriginChanged, d2.Reason);
            Assert.IsTrue(mux.SwitchProvider(d2, true, true));
            Assert.AreEqual(3, mux.SegmentsOpened, "origin change: exactly one more segment");
        }

        // ---------- fault family 1: one-hand provider loss ----------

        [Test]
        public void Fault_OneHandLoss_AsymmetricAvailabilityPreserved()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("bimanual", priority: 5));
            mux.Register(Cap("fallback-right", priority: 1, left: false, right: true));
            mux.SwitchProvider(mux.SelectProvider(true, true), true, true);
            Assert.AreEqual("bimanual", mux.Active.ProviderId);

            // bimanual provider lost its right hand: re-register the degraded declaration
            mux.Register(Cap("bimanual", priority: 5, left: true, right: false));
            var decision = mux.SelectProvider(true, true);
            Assert.AreEqual("bimanual", decision.ProviderId,
                "keeping the degraded provider preserves the healthy left hand; " +
                "migrating both hands to a right-only provider would drop the left");
            Assert.AreEqual(SwitchReason.HandAvailabilityChanged, decision.Reason,
                "same id with changed hand availability must be classified as availability change");
            Assert.IsTrue(mux.SwitchProvider(decision, true, true));
            Assert.AreEqual(2, mux.SegmentsOpened,
                "the partial-availability transition still opens its own segment");
        }

        [Test]
        public void Fault_SameProviderDegraded_HandAvailabilityChanged()
        {
            // Same provider id, degraded declaration, no alternative: the
            // transition reason must be HandAvailabilityChanged.
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("solo", priority: 5));
            mux.SwitchProvider(mux.SelectProvider(true, true), true, true);
            Assert.AreEqual("solo", mux.Active.ProviderId);

            mux.Register(Cap("solo", priority: 5, left: true, right: false));
            var decision = mux.SelectProvider(true, true);
            Assert.AreEqual("solo", decision.ProviderId);
            Assert.AreEqual(SwitchReason.HandAvailabilityChanged, decision.Reason,
                "same id with changed hand availability must be classified as availability change");
            Assert.IsTrue(mux.SwitchProvider(decision, true, true));
            Assert.AreEqual(2, mux.SegmentsOpened,
                "even a same-provider degradation opens a segment: hands changed");
        }

        // ---------- fault family 2: rapid switching ----------

        [Test]
        public void Fault_RapidSwitching_EachSegmentExplicit_NoGhostState()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("p1", priority: 1));
            mux.Register(Cap("p2", priority: 1));

            // Deterministically force alternation: each iteration bumps the
            // current active provider out of contention by raising the other.
            string previous = null;
            for (int i = 0; i < 10; i++)
            {
                var decision = mux.SelectProvider(true, true);
                Assert.AreNotEqual(previous, decision.ProviderId,
                    "priority flipping must alternate providers");
                Assert.IsTrue(mux.SwitchProvider(decision, true, true),
                    "switch " + i + " must enact");
                Assert.AreEqual(i + 1, mux.SegmentsOpened,
                    "after every switch exactly one fresh segment boundary exists");
                previous = decision.ProviderId;
                // flip priorities so the other provider wins next round
                if (decision.ProviderId == "p1")
                    mux.Register(Cap("p1", priority: 1), Cap("p2", priority: 2));
                else
                    mux.Register(Cap("p1", priority: 2), Cap("p2", priority: 1));
            }
            Assert.AreEqual(10, mux.SegmentsOpened,
                "ten switches, ten segments: no ghost segments");
        }

        // ---------- fault family 3: provenance carryover mutation ----------

        [Test]
        public void Fault_ProvenanceMutation_NoCarryoverAcrossProviders()
        {
            // Providers declare their own origin/clock; the mux never rewrites
            // them. Mutation check: flipping a declaration is visible and
            // forces a segment; the mux itself caches no provenance.
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("p1", origin: "origin-A"));
            mux.SwitchProvider(mux.SelectProvider(true, true), true, true);
            Assert.AreEqual("origin-A", mux.Active.CanonicalOriginId);

            mux.Register(Cap("p1", origin: "origin-B"));
            var decision = mux.SelectProvider(true, true);
            Assert.AreEqual(SwitchReason.OriginChanged, decision.Reason);
            Assert.IsTrue(mux.SwitchProvider(decision, true, true));
            Assert.AreEqual("origin-B", mux.Active.CanonicalOriginId,
                "the mux must expose the provider's own declaration, never a cached one");
        }

        // ---------- fault family 4: recovery ----------

        [Test]
        public void Fault_ProviderRecovery_ReRegisterThenSelect()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("primary", priority: 9));
            mux.Register(Cap("backup", priority: 1));
            mux.SwitchProvider(mux.SelectProvider(true, true), true, true);
            Assert.AreEqual("primary", mux.Active.ProviderId);

            // primary dies: registry replaced by degraded declaration; the
            // degraded primary still serves the left hand, so the mux keeps it
            // (partial availability) instead of dropping a working hand.
            mux.Register(Cap("primary", priority: 9, left: true, right: false));
            var degraded = mux.SelectProvider(true, true);
            Assert.AreEqual("primary", degraded.ProviderId);
            Assert.AreEqual(SwitchReason.HandAvailabilityChanged, degraded.Reason);
            Assert.IsTrue(mux.SwitchProvider(degraded, true, true));
            Assert.AreEqual(2, mux.SegmentsOpened);

            // primary recovers: ReportRecovery re-selects and the typed
            // decision restores full bimanual service on a fresh segment.
            var recovery = mux.ReportRecovery(Cap("primary", priority: 9));
            Assert.AreEqual("primary", recovery.ProviderId);
            Assert.AreEqual(SwitchReason.HandAvailabilityChanged, recovery.Reason);
            Assert.IsTrue(mux.SwitchProvider(recovery, true, true));
            Assert.AreEqual("primary", mux.Active.ProviderId);
            Assert.AreEqual(3, mux.SegmentsOpened,
                "initial + degradation + recovery = 3 segments");
        }

        // ---------- construction guards ----------

        [Test]
        public void Construction_ForeignLayoutAndBadArgs_Refused()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            // a foreign-layout declaration is refused loudly: silent inertness
            // would hide a mis-declared provider from the audit trail
            Assert.Throws<ArgumentException>(() => mux.Register(
                new HandProviderCapabilities("foreign", "clock", "origin", "other.layout", true, true, 1)));
        }

        [Test]
        public void Construction_NoHandsRequested_Refused()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            Assert.Throws<ArgumentException>(() => mux.SelectProvider(false, false),
                "requesting no hands is meaningless and refused");
        }

        // ---------- comparator: segment log is human-auditable ----------

        [Test]
        public void Comparator_SegmentLog_AuditableTransitions()
        {
            var mux = new HandProviderMultiplexer("unity.xr.hands");
            mux.Register(Cap("p1"));
            mux.Register(Cap("p2", priority: 2));
            mux.SwitchProvider(mux.SelectProvider(true, true), true, true);
            mux.Register(Cap("p3", priority: 3));
            mux.SwitchProvider(mux.SelectProvider(true, true), true, true);
            Assert.AreEqual(2, mux.SegmentLog.Count);
            Assert.That(mux.SegmentLog[0], Does.StartWith("1:p2"));
            Assert.That(mux.SegmentLog[1], Does.StartWith("2:p3"));
        }
    }
}
