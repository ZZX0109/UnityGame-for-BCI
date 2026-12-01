using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H07-102 targeted EditMode tests: tracking-loss cancellation,
    /// recovery gating, frozen clock and episode-ledger reset over the
    /// accepted H08 event surface. Core metric: injected short/long loss with
    /// zero ghost events; automatic full-assistance takeover is refused.
    /// </summary>
    public class GLMH07102Tests
    {
        /// <summary>Opens the initial admission gate (3 consecutive measured reports).</summary>
        private static void OpenGate(GLMH07102Runtime rt, double t0)
        {
            rt.Report(true, t0, 0);
            rt.Report(true, t0 + 0.1, 0);
            rt.Report(true, t0 + 0.2, 0);
        }

        private static FingerContactEvent Down(FingerContactFinger f, int objectId, double t,
            FingerContactHand hand = FingerContactHand.Left)
        {
            return new FingerContactEvent
            {
                Type = FingerContactEventType.Down, Hand = hand, Finger = f, ObjectId = objectId,
                Time = t, TruthSource = FingerContactTruthSource.EngineCollision,
            };
        }

        private static FingerContactEvent Up(FingerContactFinger f, int objectId, double t,
            FingerContactHand hand = FingerContactHand.Left)
        {
            return new FingerContactEvent
            {
                Type = FingerContactEventType.Up, Hand = hand, Finger = f, ObjectId = objectId,
                Time = t, TruthSource = FingerContactTruthSource.EngineCollision,
            };
        }

        private static FingerContactEvent Held(FingerContactFinger f, int objectId, double t,
            FingerContactHand hand = FingerContactHand.Left)
        {
            return new FingerContactEvent
            {
                Type = FingerContactEventType.Held, Hand = hand, Finger = f, ObjectId = objectId,
                Time = t, TruthSource = FingerContactTruthSource.EngineCollision,
            };
        }

        private static int CountInjected(List<SupervisedOutput> outputs, SupervisorInjectedKind kind)
        {
            int n = 0;
            foreach (var o in outputs)
                if (o.Injected && o.InjectedKind == kind) n++;
            return n;
        }

        private static int CountRelayed(List<SupervisedOutput> outputs, FingerContactEventType type)
        {
            int n = 0;
            foreach (var o in outputs)
                if (!o.Injected && o.Event.Type == type) n++;
            return n;
        }

        // ------------------------------------------------------------------
        // Loss cancellation: exactly-once, no ghost terminals
        // ------------------------------------------------------------------

        [Test]
        public void Loss_AfterDown_InjectsExactlyOneCancelPerFinger_NoGhostUpDown()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.1), 0));
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Thumb, 102, 1.2), 0));

            var report = rt.Report(false, 1.3);
            Assert.IsTrue(report.Accepted, "a lost report is a valid input");
            var out1 = rt.Drain();

            Assert.AreEqual(2, CountInjected(out1, SupervisorInjectedKind.LossCancel),
                "each active episode gets exactly one injected Cancel");
            Assert.AreEqual(2, CountRelayed(out1, FingerContactEventType.Down),
                "the two producer Down events were relayed before loss");
            Assert.AreEqual(0, CountRelayed(out1, FingerContactEventType.Up),
                "no synthetic Up may appear (ghost terminal)");
            Assert.AreEqual(0, CountRelayed(out1, FingerContactEventType.Held));
            foreach (var o in out1)
                if (o.Injected && o.InjectedKind == SupervisorInjectedKind.LossCancel)
                    Assert.AreEqual(FingerContactEventType.Cancel, o.Event.Type);

            // Repeated lost reports are idempotent: no further cancels.
            rt.Report(false, 1.4);
            rt.Report(false, 1.5);
            Assert.AreEqual(0, rt.Drain().Count, "repeated loss must be a no-op");
            Assert.AreEqual(2, rt.CancelledEpisodes);
        }

        [Test]
        public void Loss_ShortAndLong_BothZeroGhostEvents()
        {
            // Short loss (1 lost report) then recovery.
            var rt = new GLMH07102Runtime(FingerContactHand.Left, recoveryGateFrames: 2);
            OpenGate(rt, 1.0);
            rt.Submit(Down(FingerContactFinger.Index, 101, 1.1), 0);
            rt.Report(false, 1.2);           // short loss
            rt.Report(true, 1.3);            // gate 1/2
            rt.Report(true, 1.4);            // gate 2/2 -> reset marker
            var shortLossOut = rt.Drain();
            Assert.AreEqual(1, CountInjected(shortLossOut, SupervisorInjectedKind.LossCancel));
            Assert.AreEqual(2, CountInjected(shortLossOut, SupervisorInjectedKind.ResetMarker),
                "one marker for the initial admission gate, one for the short-loss recovery");

            // Long loss (10 lost reports) — same guarantees, no event explosion.
            // The Middle Down is accepted only while the runtime is measured
            // and ungated, so drive one measured report first (the gate is
            // already open after the short-loss recovery).
            rt.Report(true, 1.5);
            rt.Submit(Down(FingerContactFinger.Middle, 103, 2.0), 0);
            for (double t = 2.1; t < 3.2; t += 0.1) rt.Report(false, t);
            var longOut = rt.Drain();
            Assert.AreEqual(1, CountRelayed(longOut, FingerContactEventType.Down),
                "the Middle Down must relay before the long loss");
            Assert.AreEqual(1, CountInjected(longOut, SupervisorInjectedKind.LossCancel),
                "long loss still cancels each episode exactly once: Index from short loss is already closed");
            Assert.AreEqual(0, CountInjected(longOut, SupervisorInjectedKind.ResetMarker),
                "no reset marker belongs to the long-loss section after the drain boundary");
            Assert.AreEqual(0, CountRelayed(longOut, FingerContactEventType.Up),
                "zero ghost terminals during a long loss");
        }

        // ------------------------------------------------------------------
        // Recovery gate: suppress until N consecutive measured reports
        // ------------------------------------------------------------------

        [Test]
        public void RecoveryGate_SuppressesEventsUntilConsecutiveMeasuredReports()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left, recoveryGateFrames: 3);
            rt.Report(true, 1.0);
            rt.Report(false, 1.1);           // loss, cancels nothing (no episodes)
            rt.Drain();

            // Producer events during loss and gate are refused, typed.
            Assert.AreEqual(SupervisedRelay.RefusedInLoss, rt.Submit(Down(FingerContactFinger.Index, 101, 1.2), 0));
            Assert.AreEqual(SupervisedRelay.RefusedInLoss, rt.Submit(Held(FingerContactFinger.Index, 101, 1.2), 0));

            Assert.IsTrue(rt.Report(true, 1.3).Accepted);   // gate 1
            Assert.AreEqual(SupervisedRelay.RefusedInRecoveryGate,
                rt.Submit(Down(FingerContactFinger.Index, 101, 1.3), 0));
            Assert.IsTrue(rt.Report(true, 1.4).Accepted);   // gate 2
            Assert.IsTrue(rt.Report(true, 1.5).Accepted);   // gate 3 -> open
            Assert.IsFalse(rt.RecoveryGatePending);

            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.6), 0),
                "after the gate passes, producer events flow again");
            var out1 = rt.Drain();
            Assert.AreEqual(1, CountRelayed(out1, FingerContactEventType.Down));
            Assert.AreEqual(1, CountInjected(out1, SupervisorInjectedKind.ResetMarker),
                "gate completion emits exactly one reset marker");
        }

        [Test]
        public void RecoveryGate_AnyLostReportRestartsTheGate()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left, recoveryGateFrames: 3);
            rt.Report(true, 1.0);
            rt.Report(false, 1.1);
            rt.Report(true, 1.2);            // gate 1/3
            rt.Report(true, 1.3);            // gate 2/3
            rt.Report(false, 1.4);           // loss again -> restart
            Assert.AreEqual(0, rt.GateProgress);
            Assert.IsTrue(rt.RecoveryGatePending);

            rt.Report(true, 1.5);
            rt.Report(true, 1.6);
            rt.Report(true, 1.7);
            Assert.IsFalse(rt.RecoveryGatePending, "three consecutive measured reports open the gate");
            rt.Drain();
        }

        // ------------------------------------------------------------------
        // Frozen clock: injected events carry the last measured timestamp
        // ------------------------------------------------------------------

        [Test]
        public void FrozenClock_InjectsCarryLastMeasuredTime_NeverAdvancesDuringLoss()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 5.0);
            rt.Submit(Down(FingerContactFinger.Index, 101, 5.2), 0);
            rt.Report(false, 99.0);          // loss "at" a later wall time
            rt.Report(false, 99.1);

            var out1 = rt.Drain();
            Assert.AreEqual(1, CountInjected(out1, SupervisorInjectedKind.LossCancel));
            foreach (var o in out1)
                if (o.Injected)
                    Assert.AreEqual(5.2, o.Event.Time, 1e-12,
                        "injected events must carry the frozen (last measured) clock, not the loss wall time");
            Assert.AreEqual(5.2, rt.FrozenTimeSeconds, 1e-12);

            // A producer event with a stale (pre-frozen) time is refused.
            rt.Report(true, 6.0);
            rt.Report(true, 6.0);
            rt.Report(true, 6.0);
            rt.Drain();
            Assert.AreEqual(SupervisedRelay.RefusedTerminalWithoutEpisode,
                rt.Submit(Up(FingerContactFinger.Index, 101, 5.5), 0),
                "after loss-cancelled recovery the old episode is gone: a late Up is typed-refused");
        }

        // ------------------------------------------------------------------
        // Ledger reset: post-recovery contacts open fresh episodes
        // ------------------------------------------------------------------

        [Test]
        public void LedgerReset_PostRecoveryDownOpensFreshEpisode_OldObjectGone()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            rt.Submit(Down(FingerContactFinger.Index, 101, 1.0), 0);
            rt.Report(false, 1.1);           // cancels Index@101

            // Recovery with the default 3-measured-report gate.
            rt.Report(true, 1.2);
            rt.Report(true, 1.3);
            rt.Report(true, 1.4);
            Assert.IsFalse(rt.RecoveryGatePending);
            rt.Drain();

            // The same (finger, object) pair must be legally Down-able again:
            // the reset cleared the ledger, so this is a fresh episode.
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.4), 0),
                "post-reset Down must open a fresh episode, not be refused as duplicate");
            Assert.AreEqual(1, rt.ActiveEpisodes);
        }

        [Test]
        public void DuplicateDownAndOrphanTerminal_AreTypedRefused()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            rt.Report(true, 1.0);
            rt.Report(true, 1.0);
            OpenGate(rt, 1.0);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.0), 0));
            Assert.AreEqual(SupervisedRelay.RefusedDuplicateDown, rt.Submit(Down(FingerContactFinger.Index, 101, 1.0), 0));
            Assert.AreEqual(SupervisedRelay.RefusedTerminalWithoutEpisode,
                rt.Submit(Up(FingerContactFinger.Thumb, 102, 1.0), 0));
        }

        // ------------------------------------------------------------------
        // Review r1: wrong-object terminal must NOT tear down the live episode
        // ------------------------------------------------------------------

        [Test]
        public void WrongObjectUp_DoesNotTearDownActiveEpisode()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            rt.Report(true, 1.0);
            rt.Report(true, 1.0);
            rt.Report(true, 1.0); // gate open (initial admission gate requires measured reports)
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.0), 0));

            // A late Up for a DIFFERENT object on the same finger must be refused
            // and the live episode (object 101) must survive.
            Assert.AreEqual(SupervisedRelay.RefusedTerminalWithoutEpisode,
                rt.Submit(Up(FingerContactFinger.Index, 999, 1.1), 0));
            Assert.AreEqual(1, rt.ActiveEpisodes, "the current episode must survive a wrong-object Up");

            // The correct-object Up still closes it.
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Up(FingerContactFinger.Index, 101, 1.2), 0));
            Assert.AreEqual(0, rt.ActiveEpisodes);
        }

        [Test]
        public void WrongObjectCancel_PreservesEpisode_AcrossLossRecovery()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            rt.Report(true, 1.0);
            rt.Report(true, 1.0);
            OpenGate(rt, 1.0);
            rt.Submit(Down(FingerContactFinger.Index, 101, 1.0), 0);

            // Loss injects the authoritative Cancel for object 101.
            rt.Report(false, 1.1);
            var drained = rt.Drain();
            Assert.AreEqual(1, CountInjected(drained, SupervisorInjectedKind.LossCancel));
            FingerContactEvent lossCancel = default;
            foreach (var o in drained)
                if (o.Injected && o.InjectedKind == SupervisorInjectedKind.LossCancel)
                    lossCancel = o.Event;
            Assert.AreEqual(101, lossCancel.ObjectId, "the injected Cancel names the active object");

            // Recovery gate reopens the runtime.
            rt.Report(true, 1.2);
            rt.Report(true, 1.3);
            rt.Report(true, 1.4);
            rt.Submit(Down(FingerContactFinger.Index, 101, 1.5), 0);

            // A stale Cancel from BEFORE the recovery (old episode ledger) is
            // refused: its pre-recovery timestamp is strictly older than the
            // frozen clock.
            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime,
                rt.Submit(Cancel(FingerContactFinger.Index, 101, 0.9), 0));
            Assert.AreEqual(1, rt.ActiveEpisodes, "the post-recovery episode survives the stale cancel");

            // A same-finger wrong-object cancel is refused without teardown.
            Assert.AreEqual(SupervisedRelay.RefusedTerminalWithoutEpisode,
                rt.Submit(Cancel(FingerContactFinger.Index, 999, 1.6), 0));
            Assert.AreEqual(1, rt.ActiveEpisodes, "the current episode survives a wrong-object Cancel");
        }

        [Test]
        public void PostRecoveryLateHeld_FromBeforeLoss_IsRefused()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.1), 0));
            var preLossHeld = Held(FingerContactFinger.Index, 101, 1.2);

            // Loss cancels the episode; recovery reopens the gate.
            rt.Report(false, 1.3);
            rt.Report(true, 1.4);
            rt.Report(true, 1.5);
            rt.Report(true, 1.6);

            // The pre-loss Held now names an episode that no longer exists in
            // the current ledger: refused, no ghost Held in the stream.
            Assert.AreEqual(SupervisedRelay.RefusedTerminalWithoutEpisode,
                rt.Submit(preLossHeld, 0),
                "a Held from before the loss must not pass after recovery without a new Down");
            Assert.AreEqual(0, rt.ActiveEpisodes);

            // A fresh Down re-opens the episode and a new Held relays.
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.7), 0));
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Held(FingerContactFinger.Index, 101, 1.8), 0));
            var out1 = rt.Drain();
            Assert.AreEqual(1, CountRelayed(out1, FingerContactEventType.Held));
        }

        [Test]
        public void ProducerRestart_NewEpochAdmitted_OldEpochRefused()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.1), 0));

            // Loss + recovery establishes the epoch boundary at the reset marker;
            // the measured acceptance binds epoch 1 (r5 authority).
            rt.Report(false, 1.2);
            rt.Report(true, 1.3, 1);
            rt.Report(true, 1.4, 1);
            rt.Report(true, 1.5, 1);
            rt.Drain();
            Assert.IsTrue(rt.HasAuthoritativeEpoch);
            Assert.AreEqual(1, rt.AuthoritativeEpoch);

            // The first post-recovery submission under the AUTHORITATIVE epoch
            // is admitted (a producer that RESTARTS at sequence 1).
            var restarted = Down(FingerContactFinger.Thumb, 102, 9.0);
            restarted.Sequence = 1;
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(restarted, 1),
                "a new-epoch producer restarting at sequence 1 must be admitted");

            // A delayed PRIOR-epoch event (epoch -1, numerically HIGH sequence)
            // is refused: the epoch value, not the sequence number, decides.
            var delayed = Down(FingerContactFinger.Ring, 103, 9.1);
            delayed.Sequence = 9999;
            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime, rt.Submit(delayed, -1),
                "a prior-epoch event is refused even with a high sequence number");
        }

        // ------------------------------------------------------------------
        // Rework r4: epoch binding authority + timing
        // ------------------------------------------------------------------

        [Test]
        public void R5_OldEpochFirstArrivalAfterMeasuredRecovery_IsRefused()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.1), 0));

            // Loss; measured recovery binds the AUTHORITATIVE epoch 5.
            rt.Report(false, 1.2);
            rt.Report(true, 1.3, 5);
            rt.Report(true, 1.4, 5);
            rt.Report(true, 1.5, 5);
            rt.Drain();
            Assert.AreEqual(5, rt.AuthoritativeEpoch);

            // The FIRST timestamp-valid arrival after recovery carries the OLD
            // epoch 0 (r5 defect scenario: previously this event could re-bind
            // epoch 0 because Submit bound on first sight). It must be refused
            // AND leave the authoritative binding untouched.
            var stale = Down(FingerContactFinger.Ring, 103, 9.0);
            stale.Sequence = 9999;
            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime, rt.Submit(stale, 0),
                "the old-epoch first arrival is refused");

            // The binding is still 5 and the legitimate epoch-5 producer passes.
            Assert.AreEqual(5, rt.AuthoritativeEpoch);
            Assert.AreEqual(SupervisedRelay.Forwarded,
                rt.Submit(Down(FingerContactFinger.Thumb, 102, 9.1), 5),
                "the authoritative epoch still rules after the stale arrival");
        }

        [Test]
        public void R5_EpochCheckHappensAfterEpisodeValidation()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.1), 0));

            // A Held naming an episode that does not exist (Ring never went
            // Down) must be refused on EPISODE grounds, and its epoch claim
            // (7) must not be observed as a binding or a conflict.
            var orphan = Held(FingerContactFinger.Ring, 777, 1.2);
            Assert.AreEqual(SupervisedRelay.RefusedTerminalWithoutEpisode, rt.Submit(orphan, 7),
                "episode semantics refuse the event before its epoch is even considered");

            // The authoritative epoch (0) still rules; epoch 7 stays foreign.
            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime,
                rt.Submit(Down(FingerContactFinger.Ring, 102, 1.3), 7),
                "epoch 7 never became the binding via the orphan event");
        }

        [Test]
        public void R5_LostAndStaleReports_NeverChangeTheBinding()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            rt.Report(false, 1.2);
            rt.Report(true, 1.3, 4);
            rt.Report(true, 1.4, 4);
            rt.Report(true, 1.5, 4);
            Assert.AreEqual(4, rt.AuthoritativeEpoch);

            // A stale measured report (older than frozen clock) classifies as
            // loss and must NOT re-bind (even with a different epoch value).
            rt.Report(true, 1.0, 9);
            Assert.AreEqual(4, rt.AuthoritativeEpoch, "stale report cannot re-bind");
            // A lost report cannot re-bind either.
            rt.Report(false, 1.6, 9);
            Assert.AreEqual(4, rt.AuthoritativeEpoch, "lost report cannot re-bind");
        }

        [Test]
        public void R4_DelayedEventDuringLoss_MustNotPinTheOldEpoch()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.1), 0));

            // Loss begins; the producer goes down.
            rt.Report(false, 1.2);

            // A delayed PRE-LOSS event (epoch 0) arrives while in loss: it is
            // refused AND must not re-bind the epoch learning (r4 defect: the
            // old code bound the epoch before the loss check).
            var delayed = Down(FingerContactFinger.Ring, 103, 1.15);
            delayed.Sequence = 9999;
            Assert.AreEqual(SupervisedRelay.RefusedInLoss, rt.Submit(delayed, 0),
                "the delayed pre-loss event is refused in loss");

            // Recovery: gate opens on 3 consecutive measured reports; the
            // measured acceptance binds epoch 1 (r5 authority).
            rt.Report(true, 1.3, 1);
            rt.Report(true, 1.4, 1);
            rt.Report(true, 1.5, 1);
            rt.Drain();

            // The RECOVERED producer (epoch 1, restart at seq 1) must be
            // admitted — the delayed event must not have pinned epoch 0.
            var recovered = Down(FingerContactFinger.Thumb, 102, 9.0);
            recovered.Sequence = 1;
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(recovered, 1),
                "the recovered producer matches the authoritative epoch; the in-loss delayed event must not pin the old one");
        }

        [Test]
        public void R4_EventDuringRecoveryGate_DoesNotBindEpoch()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.1), 0));

            // Loss + first two measured reports: still gated.
            rt.Report(false, 1.2);
            rt.Report(true, 1.3);
            rt.Report(true, 1.4);
            Assert.IsTrue(rt.RecoveryGatePending);

            // An event sneaks in while the gate is openING: refused, and it
            // must NOT bind the epoch (r4 defect: gate-period events could
            // re-bind the epoch before the gate opened).
            var sneak = Down(FingerContactFinger.Ring, 103, 1.45);
            sneak.Sequence = 5000;
            Assert.AreEqual(SupervisedRelay.RefusedInRecoveryGate, rt.Submit(sneak, 7),
                "gate-period events are refused");

            // Gate opens now; measured acceptance binds epoch 1.
            rt.Report(true, 1.5, 1);
            rt.Drain();

            // The real recovered producer matches the authoritative epoch; the
            // sneak event's epoch 7 must have left no trace.
            var recovered = Down(FingerContactFinger.Thumb, 102, 9.0);
            recovered.Sequence = 1;
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(recovered, 1),
                "epoch binding happens at measured acceptance, not from gate-period events");

            // And an event with the sneak's epoch 7 is now a foreign epoch.
            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime,
                rt.Submit(Down(FingerContactFinger.Middle, 104, 9.1), 7),
                "the sneak epoch never became the binding");
        }

        [Test]
        public void R4_InvalidOrStaleFirstArrival_LeavesEpochUnbound()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);

            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 2.0), 0));
            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime,
                rt.Submit(Down(FingerContactFinger.Ring, 102, 1.9), 4),
                "a stale event is refused");

            // The refused stale event's epoch 4 must NOT have re-bound: epoch
            // 0 still rules (its next event is admitted at a newer time).
            Assert.AreEqual(SupervisedRelay.Forwarded,
                rt.Submit(Held(FingerContactFinger.Index, 101, 2.1), 0),
                "the epoch binding survived the stale arrival unchanged");

            // ... while epoch 4 remains foreign.
            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime,
                rt.Submit(Down(FingerContactFinger.Thumb, 103, 2.2), 4),
                "the stale arrival's epoch never became the binding");
        }

        [Test]
        public void R4_NonFiniteTimestampFirstArrival_DoesNotBindEpoch()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);

            // NaN-time event: refused via loss classification, epoch untouched.
            var nanEvent = Down(FingerContactFinger.Index, 101, double.NaN);
            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime, rt.Submit(nanEvent, 5),
                "a non-finite-time event is refused at chronology");

            // Epoch 5 was never bound; the authoritative epoch 0 still rules.
            Assert.AreEqual(SupervisedRelay.Forwarded,
                rt.Submit(Down(FingerContactFinger.Thumb, 102, 2.0), 0));
            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime,
                rt.Submit(Down(FingerContactFinger.Ring, 103, 2.1), 5),
                "epoch 5 never became the binding");
        }

        private static FingerContactEvent Cancel(FingerContactFinger f, int objectId, double t)
        {
            return new FingerContactEvent
            {
                Type = FingerContactEventType.Cancel, Hand = FingerContactHand.Left,
                Finger = f, ObjectId = objectId, Time = t,
                TruthSource = FingerContactTruthSource.EngineCollision,
            };
        }

        [Test]
        public void InitialAdmissionGate_ContactBeforeFirstMeasuredReport_IsRefused()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);

            // Before ANY measured report, producer contact must not relay even
            // if a caller submits a Down (the runtime starts gated).
            Assert.AreEqual(SupervisedRelay.RefusedInLoss,
                rt.Submit(Down(FingerContactFinger.Index, 101, 1.0), 0),
                "the initial gate must refuse contact before the first measured report");
            Assert.AreEqual(0, rt.ActiveEpisodes);

            // After the gate opens, the same submission relays.
            rt.Report(true, 1.0);
            rt.Report(true, 1.1);
            rt.Report(true, 1.2);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.3), 0));
        }

        // ------------------------------------------------------------------
        // Side identity + provenance: assistance never becomes measurement
        // ------------------------------------------------------------------

        [Test]
        public void SideMismatch_CrossedHandEvent_IsTypedRefused()
        {
            var left = new GLMH07102Runtime(FingerContactHand.Left);
            left.Report(true, 1.0);
            Assert.AreEqual(SupervisedRelay.RefusedSideMismatch,
                left.Submit(Down(FingerContactFinger.Index, 101, 1.0, FingerContactHand.Right), 0),
                "a right-hand event submitted to the left runtime must be refused, not re-sided");
        }

        [Test]
        public void Relay_PreservesProducerProvenance_InjectedMarkedInferred()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            rt.Submit(Down(FingerContactFinger.Index, 101, 1.0), 0);
            rt.Report(false, 1.1);
            var out1 = rt.Drain();

            foreach (var o in out1)
            {
                if (o.Injected)
                {
                    Assert.AreEqual(FingerContactTruthSource.InferredContact, o.Event.TruthSource,
                        "supervisor-injected events must be labelled inferred, never engine/external");
                }
                else
                {
                    Assert.AreEqual(FingerContactTruthSource.EngineCollision, o.Event.TruthSource,
                        "relayed events must keep the producer's own provenance");
                }
            }
        }

        // ------------------------------------------------------------------
        // Construction guards
        // ------------------------------------------------------------------

        [Test]
        public void Constructor_GuardsSideAndGate()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new GLMH07102Runtime((FingerContactHand)7));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new GLMH07102Runtime(FingerContactHand.Left, recoveryGateFrames: 0));
        }

        [Test]
        public void NonFiniteTimestamp_IsLossClassRefused()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            var report = rt.Report(true, double.NaN);
            Assert.IsFalse(report.Accepted);
            Assert.AreEqual("NON_FINITE_TIMESTAMP", report.Code);
            Assert.IsTrue(rt.InLoss);
        }

        // ------------------------------------------------------------------
        // Deterministic two-hand concurrency: independent instances
        // ------------------------------------------------------------------

        [Test]
        public void TwoHands_InstancesAreIndependent()
        {
            var left = new GLMH07102Runtime(FingerContactHand.Left);
            var right = new GLMH07102Runtime(FingerContactHand.Right);
            OpenGate(left, 1.0);
            OpenGate(right, 1.0);
            left.Submit(Down(FingerContactFinger.Index, 101, 1.0, FingerContactHand.Left), 0);
            right.Submit(Down(FingerContactFinger.Index, 202, 1.0, FingerContactHand.Right), 0);

            left.Report(false, 1.1);         // only the left hand loses tracking
            var leftOut = left.Drain();
            var rightOut = right.Drain();

            Assert.AreEqual(1, CountInjected(leftOut, SupervisorInjectedKind.LossCancel));
            Assert.AreEqual(0, CountInjected(rightOut, SupervisorInjectedKind.LossCancel),
                "the right runtime must be untouched by left-hand loss");
            Assert.AreEqual(1, right.ActiveEpisodes);
        }

        // ------------------------------------------------------------------
        // Rework r5 (kimi-k3 review): epoch refusal must roll back EVERY
        // ledger-mutating event type — not only Down.
        // ------------------------------------------------------------------

        /// <summary>
        /// r5 review: an epoch-refused UP must NOT remove the live episode.
        /// Before the fix, the switch removed the episode before the epoch
        /// comparison, and the rollback only covered Down — so a refused Up
        /// silently killed the episode.
        /// </summary>
        [Test]
        public void Rework5_EpochRefusedUp_EpisodeSurvives()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.1), 0));
            Assert.AreEqual(1, rt.ActiveEpisodes);

            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime, rt.Submit(Up(FingerContactFinger.Index, 101, 1.2), -1));
            Assert.AreEqual(1, rt.ActiveEpisodes,
                "the episode survives a refused Up (rollback restored it)");

            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Up(FingerContactFinger.Index, 101, 1.3), 0));
            Assert.AreEqual(0, rt.ActiveEpisodes, "the real Up terminates the episode exactly once");
        }

        /// <summary>
        /// r5 review: an epoch-refused CANCEL must NOT remove the live
        /// episode either.
        /// </summary>
        [Test]
        public void Rework5_EpochRefusedCancel_EpisodeSurvives()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);
            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.1), 0));

            var cancelled = new FingerContactEvent
            {
                Type = FingerContactEventType.Cancel, Hand = FingerContactHand.Left,
                Finger = FingerContactFinger.Index, ObjectId = 101, Time = 1.2,
                TruthSource = FingerContactTruthSource.EngineCollision,
            };
            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime, rt.Submit(cancelled, -1));
            Assert.AreEqual(1, rt.ActiveEpisodes, "the episode survives a refused Cancel");

            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Held(FingerContactFinger.Index, 101, 1.3), 0));
        }

        /// <summary>
        /// r5 review: an epoch-refused DOWN must not leave a phantom episode
        /// open (the original rollback case, kept as a regression).
        /// </summary>
        [Test]
        public void Rework5_EpochRefusedDown_NoPhantomEpisode()
        {
            var rt = new GLMH07102Runtime(FingerContactHand.Left);
            OpenGate(rt, 1.0);

            Assert.AreEqual(SupervisedRelay.RefusedNotNewerTime, rt.Submit(Down(FingerContactFinger.Index, 101, 1.2), -1));
            Assert.AreEqual(0, rt.ActiveEpisodes, "a refused Down opens no episode");

            Assert.AreEqual(SupervisedRelay.Forwarded, rt.Submit(Down(FingerContactFinger.Index, 101, 1.3), 0));
            Assert.AreEqual(1, rt.ActiveEpisodes);
        }
    }
}
