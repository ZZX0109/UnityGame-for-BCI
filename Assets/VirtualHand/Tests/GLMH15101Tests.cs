using NUnit.Framework;
using System.Collections.Generic;
using Neuralife.VirtualHand.Control;
using Neuralife.VirtualHand.H15;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H15-101: assistance-mode governor over the accepted shared-control
    /// arbiter. Core invariants: the ladder never reverses silently; lost
    /// tracking latches a stop with zero ghost events; per-joint authority is
    /// recomputable from the immutable ledger evidence.
    /// </summary>
    public class GLMH15101Tests
    {
        private static float[] Ramp()
        {
            var a = new float[SharedControlArbiter.ChannelCount];
            for (int i = 0; i < a.Length; i++) a[i] = i / (float)(a.Length - 1);
            return a;
        }

        private static float[] Vec(float v)
        {
            var a = new float[SharedControlArbiter.ChannelCount];
            for (int i = 0; i < a.Length; i++) a[i] = v;
            return a;
        }

        private static JointCommandLimits InstantLimits()
        {
            var romMin = new float[JointCommandLayer.ChannelCount];
            var romMax = new float[JointCommandLayer.ChannelCount];
            var vel = new float[JointCommandLayer.ChannelCount];
            var acc = new float[JointCommandLayer.ChannelCount];
            var dof = new JointDofKind[JointCommandLayer.ChannelCount];
            for (int i = 0; i < JointCommandLayer.ChannelCount; i++)
            {
                romMin[i] = 0f; romMax[i] = 1f; vel[i] = 1e6f; acc[i] = 1e6f;
                dof[i] = i % 2 == 0 ? JointDofKind.Flexion : JointDofKind.Spread;
            }
            return new JointCommandLimits(romMin, romMax, vel, acc, dof);
        }

        private GLMH15101Runtime NewGovernor()
        {
            return new GLMH15101Runtime(InstantLimits());
        }

        // ------------------------------------------------------------------
        // 1. The ladder never reverses silently
        // ------------------------------------------------------------------

        [Test]
        public void Ladder_EscalationAccepted_SameRungAccepted()
        {
            var g = NewGovernor();
            Assert.IsTrue(g.SetMode(AssistanceMode.OnDemandAssistance, 1.0).Accepted);
            Assert.AreEqual(AssistanceMode.OnDemandAssistance, g.Mode);
            Assert.IsTrue(g.SetMode(AssistanceMode.FullAssistance, 2.0).Accepted);
            Assert.AreEqual(AssistanceMode.FullAssistance, g.Mode);
            Assert.IsTrue(g.SetMode(AssistanceMode.FullAssistance, 3.0).Accepted, "same rung set is a no-op accept");
        }

        [Test]
        public void Ladder_DeEscalationTypedRefused_ModeUnchanged()
        {
            var g = NewGovernor();
            Assert.IsTrue(g.SetMode(AssistanceMode.FullAssistance, 1.0).Accepted);

            var r = g.SetMode(AssistanceMode.OnDemandAssistance, 2.0);
            Assert.IsFalse(r.Accepted);
            Assert.AreEqual(H15101Refusal.ModeReversalRefused, r.Refusal);
            Assert.AreEqual(AssistanceMode.FullAssistance, g.Mode, "the mode is untouched after a refused reversal");

            var r2 = g.SetMode(AssistanceMode.UserAutonomous, 3.0);
            Assert.IsFalse(r2.Accepted);
            Assert.AreEqual(H15101Refusal.ModeReversalRefused, r2.Refusal);
            Assert.AreEqual(AssistanceMode.FullAssistance, g.Mode);

            Assert.AreEqual(3, g.ModeChangesRequested);
            Assert.AreEqual(1, g.ModeChangesAccepted);
            Assert.AreEqual(2, g.ModeChangesRefused, "requested = accepted + refused");
        }

        [Test]
        public void StopResetsLadder_FromAnyRung_DownIsThenExplicit()
        {
            var g = NewGovernor();
            Assert.IsTrue(g.SetMode(AssistanceMode.FullAssistance, 1.0).Accepted);

            GovernorEvent journal;
            g.RequestStop(2.0, out journal);
            Assert.AreEqual(AssistanceMode.UserAutonomous, g.Mode, "the stop resets the ladder explicitly");
            Assert.IsTrue(g.StopLatched);
            Assert.AreEqual("STOP", journal.Kind);

            // after resume the ladder starts from the bottom, so escalation is legal again
            g.Resume(3.0, out journal);
            Assert.IsFalse(g.StopLatched);
            Assert.IsTrue(g.SetMode(AssistanceMode.OnDemandAssistance, 4.0).Accepted);
        }

        // ------------------------------------------------------------------
        // 2. Lost-tracking stop: no ghost events
        // ------------------------------------------------------------------

        [Test]
        public void LostTracking_NullMeasurement_LatchesStopAndNeverCallsArbiter()
        {
            var g = NewGovernor();
            Assert.IsTrue(g.SetMode(AssistanceMode.FullAssistance, 1.0).Accepted);

            var s1 = g.Step(null, null, null, 0f, 0f, 0.016f, 1.0);
            Assert.IsFalse(s1.Produced);
            Assert.AreEqual(H15101Refusal.LostTracking, s1.Refusal);
            Assert.IsNull(s1.Decision, "no decision object exists on a lost-tracking stop");
            Assert.IsTrue(g.StopLatched);

            // the accepted arbiter's command ledger is untouched - no ghost entry
            Assert.AreEqual(0, g.Arbiter.Ledger.Count);

            // the latch holds: even valid input produces nothing now
            var s2 = g.Step(Ramp(), null, null, 0f, 0f, 0.016f, 1.1);
            Assert.IsFalse(s2.Produced);
            Assert.AreEqual(H15101Refusal.StoppedLatch, s2.Refusal);
            Assert.AreEqual(0, g.Arbiter.Ledger.Count, "still zero ghost events after the latch");
        }

        [Test]
        public void LostTracking_NonFiniteMeasurement_LatchesStop()
        {
            var g = NewGovernor();
            var bad = Vec(float.NaN);
            var s = g.Step(bad, null, null, 0f, 0f, 0.016f, 1.0);
            Assert.IsFalse(s.Produced);
            Assert.AreEqual(H15101Refusal.LostTracking, s.Refusal);
            Assert.IsTrue(g.StopLatched);
            Assert.AreEqual(1, g.LostTrackingLatches);
            Assert.AreEqual(0, g.Arbiter.Ledger.Count);
        }

        [Test]
        public void StaleInput_BeyondTimeout_LatchesStop()
        {
            var g = NewGovernor();
            Assert.IsTrue(g.Step(Ramp(), null, null, 0f, 0f, 0.016f, 1.0).Produced);

            // a gap beyond the default 1 s window latches the stop BEFORE arbitrating
            var s = g.Step(Ramp(), null, null, 0f, 0f, 0.016f, 1.0 + 2.0);
            Assert.IsFalse(s.Produced);
            Assert.AreEqual(H15101Refusal.StoppedLatch, s.Refusal);
            Assert.IsTrue(g.StopLatched);
            Assert.AreEqual(1, g.Arbiter.Ledger.Count, "only the first (fresh) step reached the arbiter");
        }

        [Test]
        public void StopLatch_UnlocksWithResume_OnlyThenProductionRestarts()
        {
            var g = NewGovernor();
            g.RequestStop(1.0, out var journal);
            var blocked = g.Step(Ramp(), null, null, 0f, 0f, 0.016f, 1.1);
            Assert.AreEqual(H15101Refusal.StoppedLatch, blocked.Refusal);

            g.Resume(1.2, out journal);
            var ok = g.Step(Ramp(), null, null, 0f, 0f, 0.016f, 1.3);
            Assert.IsTrue(ok.Produced, "an explicit resume re-arms production");
            Assert.AreEqual(1, g.Arbiter.Ledger.Count);
        }

        // ------------------------------------------------------------------
        // 3. Mode-governed authority + veto
        // ------------------------------------------------------------------

        [Test]
        public void UserAutonomous_ForcesZeroAuthority_UserContributionExact()
        {
            var g = NewGovernor();
            var user = Ramp();
            var s = g.Step(user, null, Vec(0.9f), 0.8f, 0f, 0.016f, 1.0);
            Assert.IsTrue(s.Produced);
            Assert.AreEqual(AssistanceMode.UserAutonomous, s.Mode);
            Assert.AreEqual(0f, s.Decision.AuthorityApplied, "autonomous mode forces authority 0");
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(user[c], s.Decision.PreCommand[c], 1e-6f,
                    "the user contribution is reproduced exactly (no assistance blend)");
            }
        }

        [Test]
        public void OnDemand_PassesDemandedAuthority_FullForcesOne()
        {
            var g = NewGovernor();
            Assert.IsTrue(g.SetMode(AssistanceMode.OnDemandAssistance, 1.0).Accepted);
            var s = g.Step(Ramp(), null, Vec(0.5f), 0.3f, 0f, 0.016f, 1.1);
            Assert.IsTrue(s.Produced);
            Assert.AreEqual(0.3f, s.Decision.AuthorityApplied, "on-demand passes the demanded authority");

            Assert.IsTrue(g.SetMode(AssistanceMode.FullAssistance, 1.2).Accepted);
            var s2 = g.Step(Ramp(), null, Vec(0.5f), 0.3f, 0f, 0.016f, 1.3);
            Assert.IsTrue(s2.Produced);
            Assert.AreEqual(1f, s2.Decision.AuthorityApplied, "full assistance forces authority 1");
        }

        [Test]
        public void Veto_LatchesStop_RecordsLedgerIndex_AndResetsLadder()
        {
            var g = NewGovernor();
            Assert.IsTrue(g.SetMode(AssistanceMode.OnDemandAssistance, 1.0).Accepted);
            var s = g.Step(Ramp(), null, Vec(0.5f), 0.5f, 0f, 0.016f, 1.1);
            Assert.IsTrue(s.Produced);
            long ledgerIndex = s.Decision.LedgerEntry.Index;

            GovernorEvent journal;
            g.Veto(ledgerIndex, 1.2, out journal);
            Assert.IsTrue(g.StopLatched);
            Assert.AreEqual(AssistanceMode.UserAutonomous, g.Mode);
            Assert.AreEqual(ledgerIndex, g.LastVetoedLedgerIndex);
            Assert.AreEqual("VETO", journal.Kind);
            Assert.AreEqual(ledgerIndex, journal.VetoedLedgerIndex);

            var blocked = g.Step(Ramp(), null, null, 0f, 0f, 0.016f, 1.3);
            Assert.AreEqual(H15101Refusal.StoppedLatch, blocked.Refusal);
        }

        [Test]
        public void ModeChangeWhileStopped_Refused()
        {
            var g = NewGovernor();
            g.RequestStop(1.0, out var journal);
            var r = g.SetMode(AssistanceMode.FullAssistance, 1.1);
            Assert.IsFalse(r.Accepted);
            Assert.AreEqual(H15101Refusal.ModeChangeWhileStopped, r.Refusal);
        }

        // ------------------------------------------------------------------
        // 4. Per-joint authority recomputable from ledger evidence
        // ------------------------------------------------------------------

        [Test]
        public void PerChannelAuthority_RecomputesExactlyFromLedger()
        {
            var g = NewGovernor();
            Assert.IsTrue(g.SetMode(AssistanceMode.OnDemandAssistance, 1.0).Accepted);
            var user = Ramp();
            var assist = Vec(0.4f);
            var s = g.Step(user, null, assist, 0.6f, 0f, 0.016f, 1.1);
            Assert.IsTrue(s.Produced);

            var entry = s.Decision.LedgerEntry;
            var perChannel = GLMH15101Runtime.RecomputePerChannelAuthority(entry);
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                float expected = assist[c] != 0f ? 0.6f : 0f;
                Assert.AreEqual(expected, perChannel[c], 1e-6f,
                    "each channel's applied authority is recomputable from the ledger entry alone");
            }

            // the pre-command also recomputes exactly
            var recomputed = GLMH15101Runtime.RecomputePreCommand(entry);
            var recorded = entry.PreCommand;
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(recorded[c], recomputed[c], 1e-6f, "the pre-command recomputes from evidence");
            }
        }

        [Test]
        public void PerChannelAuthority_RefusedEntry_AllZero()
        {
            var g = NewGovernor();
            // force an arbiter refusal: confidence out of range
            var s = g.Step(Ramp(), null, null, 0f, 1.5f, 0.016f, 1.0);
            Assert.IsFalse(s.Produced);
            Assert.IsNotNull(s.Decision, "the arbiter refusal decision is surfaced");
            Assert.AreEqual(1, g.Arbiter.Ledger.Count, "the refusal is ledgered by the accepted arbiter");

            var entry = g.Arbiter.Ledger.Entries[0];
            var perChannel = GLMH15101Runtime.RecomputePerChannelAuthority(entry);
            foreach (float v in perChannel)
            {
                Assert.AreEqual(0f, v, "no control, no applied authority on any channel");
            }
            Assert.IsNull(GLMH15101Runtime.RecomputePreCommand(entry), "refused entries have no command to recompute");
        }

        // ------------------------------------------------------------------
        // 5. Governor journal + denominators
        // ------------------------------------------------------------------

        [Test]
        public void GovernorJournal_IsAppendOnlyAndComplete()
        {
            var g = NewGovernor();
            g.SetMode(AssistanceMode.OnDemandAssistance, 1.0);
            g.Step(Ramp(), null, null, 0f, 0f, 0.016f, 1.1);
            g.RequestStop(1.2, out var j1);
            g.Resume(1.3, out var j2);
            g.Veto(-1, 1.4, out var j3);

            Assert.AreEqual(3, g.Events.Count, "mode sets are counted, not journaled - the journal holds user-authority events only");
            Assert.AreEqual("STOP", g.Events[0].Kind);
            Assert.AreEqual("RESUME", g.Events[1].Kind);
            Assert.AreEqual("VETO", g.Events[2].Kind);
            Assert.AreEqual(-1, g.Events[2].VetoedLedgerIndex, "veto with nothing produced refers to -1");
        }

        [Test]
        public void StepDenominators_ExplicitAndConsistent()
        {
            var g = NewGovernor();
            g.Step(Ramp(), null, null, 0f, 0f, 0.016f, 1.0);            // arbitrated
            g.Step(null, null, null, 0f, 0f, 0.016f, 1.1);              // lost tracking
            g.Step(Ramp(), null, null, 0f, 0f, 0.016f, 1.2);            // latched
            Assert.AreEqual(3, g.StepsRequested);
            Assert.AreEqual(1, g.StepsArbitrated);
            Assert.AreEqual(2, g.StepsRefusedByGovernor);
            Assert.AreEqual(3, g.StepsArbitrated + g.StepsRefusedByGovernor,
                "arbitrated + governor-refused = requested");
        }

        [Test]
        public void NonFiniteStepTime_TypedRefusal()
        {
            var g = NewGovernor();
            var s = g.Step(Ramp(), null, null, 0f, 0f, 0.016f, double.NaN);
            Assert.IsFalse(s.Produced);
            Assert.AreEqual(H15101Refusal.NonFiniteTime, s.Refusal);
        }

        [Test]
        public void Constructor_RejectsBadTimeout()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new GLMH15101Runtime(InstantLimits(), double.NaN));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new GLMH15101Runtime(InstantLimits(), 0.0));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new GLMH15101Runtime(InstantLimits(), -1.0));
        }
    }
}
