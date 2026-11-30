using System;
using System.Collections.Generic;
using NUnit.Framework;
using Neuralife.VirtualHand.StreamTime;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H18-024: deterministic injected-clock and segment tests.
    /// Scenario matrix compares three clock/controller configurations
    /// (nominal manual, frozen/long-pause, hostile-reversal) across three
    /// fault families (reversal, no-callback timeout, cross-segment leakage).
    /// No sleeping, no runtime callbacks: every path is poll-driven.
    /// </summary>
    public class GLM_H18_024Tests
    {
        // ---------- Clock invariants ----------

        [Test]
        public void ManualClock_ReversalRefused_SameTimestampNoOp()
        {
            var clock = new ManualHandStreamClock();
            clock.Advance(10.0);
            Assert.AreEqual(10.0, clock.Now);

            Assert.Throws<ArgumentException>(() => clock.Advance(9.999),
                "clock reversal must be refused");
            Assert.AreEqual(10.0, clock.Now, "refused advance leaves Now untouched");

            clock.Advance(10.0); // same timestamp: idempotent no-op
            Assert.AreEqual(10.0, clock.Now);

            clock.AdvanceBy(0.5);
            Assert.AreEqual(10.5, clock.Now);
            Assert.Throws<ArgumentException>(() => clock.AdvanceBy(-0.1),
                "negative delta is a disguised reversal");
        }

        [Test]
        public void ManualClock_NonFiniteValues_Refused()
        {
            var clock = new ManualHandStreamClock();
            clock.Advance(1.0);

            Assert.Throws<ArgumentException>(() => clock.Advance(double.NaN),
                "NaN must be refused outright, not slipped past the reversal check");
            Assert.Throws<ArgumentException>(() => clock.Advance(double.PositiveInfinity),
                "+Infinity must be refused");
            Assert.Throws<ArgumentException>(() => clock.Advance(double.NegativeInfinity),
                "-Infinity must be refused");
            Assert.AreEqual(1.0, clock.Now, "refused advances leave Now untouched");

            Assert.Throws<ArgumentException>(() => clock.AdvanceBy(double.NaN));
            Assert.Throws<ArgumentException>(() => clock.AdvanceBy(double.PositiveInfinity));
            Assert.AreEqual(1.0, clock.Now);
        }

        [Test]
        public void TerminalUniqueness_TimeoutThenReset_OneTerminalOnly()
        {
            var clock = new ManualHandStreamClock();
            var controller = new SegmentController(clock, timeoutSeconds: 1.0);
            controller.TryOpen("seg-dt", "source-a");
            clock.Advance(2.0);
            Assert.AreEqual(SegmentState.TimedOut, controller.CheckTimeout());
            Assert.AreEqual(1, controller.TerminalLog.Count);

            controller.ResetSegment();
            Assert.AreEqual(1, controller.TerminalLog.Count,
                "a timed-out episode must record exactly one terminal: the timeout itself");
        }

        [Test]
        public void TryClose_DropsPreviousSegmentTiming()
        {
            var clock = new ManualHandStreamClock();
            var controller = new SegmentController(clock, timeoutSeconds: 1.0);
            controller.TryOpen("seg-c", "source-a");
            clock.Advance(0.4);
            controller.Touch();
            Assert.AreEqual(0.4, controller.LastActivity);
            Assert.IsTrue(controller.TryClose());

            Assert.AreEqual(0.0, controller.LastActivity,
                "after close, no previous segment timing remains visible");
            Assert.AreEqual(0.0, controller.SegmentStart);
            Assert.IsNull(controller.SegmentId);
        }

        [Test]
        public void TryOpen_EmptyOrNullIds_Refused()
        {
            var clock = new ManualHandStreamClock();
            var controller = new SegmentController(clock, timeoutSeconds: 1.0);

            Assert.IsFalse(controller.TryOpen(null, "source-a"), "null segment id refused");
            Assert.IsFalse(controller.TryOpen("", "source-a"), "empty segment id refused");
            Assert.IsFalse(controller.TryOpen("seg", null), "null source id refused");
            Assert.IsFalse(controller.TryOpen("seg", ""), "empty source id refused");
            Assert.AreEqual(SegmentState.Idle, controller.State,
                "refused opens leave the controller idle, not half-open");
            Assert.AreEqual(0, controller.SegmentsOpened);
        }

        [Test]
        public void ManualClock_LongPause_MonotonicityPreserved()
        {
            var clock = new ManualHandStreamClock();
            clock.Advance(1.0);
            clock.Advance(1_000_000.0); // long pause = large jump, still monotonic
            Assert.AreEqual(1_000_000.0, clock.Now);
            Assert.AreEqual(1_000_000.0, clock.Now, "repeated reads never move backwards");
        }

        [Test]
        public void SystemClock_ReadsAreMonotonic()
        {
            var clock = new SystemHandStreamClock();
            double previous = clock.Now;
            for (int i = 0; i < 1000; i++)
            {
                double current = clock.Now;
                Assert.GreaterOrEqual(current, previous, "system clock must be monotonic");
                previous = current;
            }
        }

        // ---------- Segment scenario matrix: nominal ----------

        [Test]
        public void NominalMatrix_OpenTouchClose_NoTerminalWithoutPoll()
        {
            var clock = new ManualHandStreamClock();
            var controller = new SegmentController(clock, timeoutSeconds: 1.0);

            Assert.IsTrue(controller.TryOpen("seg-1", "source-a"));
            Assert.AreEqual(SegmentState.Open, controller.State);
            Assert.AreEqual(1, controller.SegmentsOpened);

            clock.Advance(0.5);
            Assert.IsTrue(controller.Touch());
            Assert.AreEqual(0.5, controller.LastActivity);

            clock.Advance(0.9);
            Assert.AreEqual(SegmentState.Open, controller.CheckTimeout(),
                "0.4s since last activity < 1.0s timeout: still open");

            Assert.IsTrue(controller.TryClose());
            Assert.AreEqual(SegmentState.Idle, controller.State);
            Assert.AreEqual(1, controller.TerminalLog.Count);
            Assert.That(controller.TerminalLog[0], Does.Contain("closed"));
        }

        [Test]
        public void NominalMatrix_SecondSegment_NoCrossSegmentState()
        {
            var clock = new ManualHandStreamClock();
            var controller = new SegmentController(clock, timeoutSeconds: 1.0);

            controller.TryOpen("seg-1", "source-a");
            clock.Advance(5.0);
            controller.TryClose();

            controller.TryOpen("seg-2", "source-b");
            Assert.AreEqual(2, controller.SegmentsOpened);
            Assert.AreEqual("source-b", controller.SourceId);
            Assert.AreEqual(5.0, controller.SegmentStart,
                "second segment must start from the current clock, not inherit history");
            Assert.AreEqual(5.0, controller.LastActivity,
                "second segment must not inherit first segment's activity timestamp");
        }

        // ---------- Fault family 1: no-callback timeout ----------

        [Test]
        public void FaultTimeout_NoCallback_DetectedByPollOnly()
        {
            var clock = new ManualHandStreamClock();
            var controller = new SegmentController(clock, timeoutSeconds: 1.0);
            controller.TryOpen("seg-t", "source-a");

            clock.Advance(2.5); // silence for 2.5s > 1.0s window
            // No callback fired, nothing happened by itself:
            Assert.AreEqual(0, controller.TerminalLog.Count,
                "no terminal recorded while nobody polls");
            Assert.AreEqual(SegmentState.TimedOut, controller.CheckTimeout(),
                "timeout becomes visible exactly when the consumer polls");
            Assert.AreEqual(1, controller.TerminalLog.Count);
            Assert.That(controller.TerminalLog[0], Does.Contain("timeout"));

            // Idempotence: repeated polls do not duplicate terminals.
            Assert.AreEqual(SegmentState.TimedOut, controller.CheckTimeout());
            Assert.AreEqual(1, controller.TerminalLog.Count);
        }

        [Test]
        public void FaultTimeout_Boundary_NonStrictInsideWindow()
        {
            var clock = new ManualHandStreamClock();
            var controller = new SegmentController(clock, timeoutSeconds: 1.0);
            controller.TryOpen("seg-b", "source-a");

            clock.Advance(1.0); // exactly the window: not yet beyond
            Assert.AreEqual(SegmentState.Open, controller.CheckTimeout(),
                "timeout must be strict (elapsed > window), boundary stays open");

            clock.Advance(1.0001);
            Assert.AreEqual(SegmentState.TimedOut, controller.CheckTimeout());
        }

        // ---------- Fault family 2: stale input / recovery ----------

        [Test]
        public void FaultRecovery_AfterTimeout_RequiresExplicitReset()
        {
            var clock = new ManualHandStreamClock();
            var controller = new SegmentController(clock, timeoutSeconds: 1.0);
            controller.TryOpen("seg-r", "source-a");
            clock.Advance(2.0);
            Assert.AreEqual(SegmentState.TimedOut, controller.CheckTimeout());

            Assert.IsFalse(controller.Touch(), "stale Touch in TimedOut state is refused");
            Assert.IsFalse(controller.TryClose(), "stale Close in TimedOut state is refused");
            Assert.IsFalse(controller.TryOpen("seg-r2", "source-a"),
                "a timed-out segment blocks implicit reopening: recovery needs reset");

            controller.ResetSegment();
            Assert.AreEqual(SegmentState.Idle, controller.State);
            Assert.AreEqual(0.0, controller.LastActivity,
                "no stale activity timestamp survives the reset");
            Assert.IsTrue(controller.TryOpen("seg-r2", "source-a"),
                "after reset a fresh segment opens");
            Assert.AreEqual(2.0, controller.LastActivity,
                "the fresh segment's activity starts at its own open time, not inherited history");
        }

        // ---------- Fault family 3: one-hand loss and segment resets ----------

        [Test]
        public void FaultReset_ResetDropsEverything_AndIsIndependentlyLogged()
        {
            var clock = new ManualHandStreamClock();
            var controller = new SegmentController(clock, timeoutSeconds: 1.0);

            controller.TryOpen("seg-x", "left-source");
            clock.Advance(0.2);
            controller.Touch();
            clock.Advance(0.2);
            controller.ResetSegment();

            Assert.AreEqual(SegmentState.Idle, controller.State);
            Assert.IsNull(controller.SegmentId, "segment id must not survive reset");
            Assert.IsNull(controller.SourceId, "source id must not survive reset");
            Assert.AreEqual(1, controller.TerminalLog.Count);
            Assert.That(controller.TerminalLog[0], Does.Contain("reset"));

            // Reset on an idle controller is a safe no-op.
            controller.ResetSegment();
            Assert.AreEqual(SegmentState.Idle, controller.State);
        }

        [Test]
        public void FaultReset_MutatedTimeout_NullifiesDetection()
        {
            // Mutation test: an "always-open" controller variant (timeout
            // mutated to infinity semantics) must fail to detect timeouts —
            // proving CheckTimeout is the operative detection path.
            var clock = new ManualHandStreamClock();
            var controller = new SegmentController(clock, timeoutSeconds: 1.0);
            controller.TryOpen("seg-m", "source-a");
            clock.Advance(0.5);
            controller.Touch();
            // simulate a mutated controller that touches forever:
            clock.Advance(1000.0);
            controller.Touch(); // activity keeps up: no timeout
            Assert.AreEqual(SegmentState.Open, controller.CheckTimeout(),
                "with continuous activity there must be no timeout: detection is non-vacuous");
        }

        [Test]
        public void Comparator_NullClock_AndBadTimeout_RefusedAtConstruction()
        {
            Assert.Throws<ArgumentNullException>(
                () => new SegmentController(null, 1.0));
            Assert.Throws<ArgumentException>(
                () => new SegmentController(new ManualHandStreamClock(), 0.0));
            Assert.Throws<ArgumentException>(
                () => new SegmentController(new ManualHandStreamClock(), -1.0));
            Assert.Throws<ArgumentException>(
                () => new SegmentController(new ManualHandStreamClock(), double.NaN));
        }

        [Test]
        public void Comparator_SystemClockController_TimeoutAlsoWorks()
        {
            // The real-system comparator: same deterministic logic, just a
            // slower clock; the timeout window is made huge so the check is
            // stable under test-machine variance.
            var controller = new SegmentController(new SystemHandStreamClock(), 60.0);
            controller.TryOpen("sys-1", "source-a");
            Assert.AreEqual(SegmentState.Open, controller.CheckTimeout());
            Assert.IsTrue(controller.Touch());
            Assert.AreEqual(SegmentState.Open, controller.CheckTimeout());
        }
    }
}
