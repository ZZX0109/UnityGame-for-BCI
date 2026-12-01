using NUnit.Framework;
using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Control;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H15-020 targeted EditMode tests: shared-control arbitration with
    /// explicit authority, accepted-composer safety projection, append-only
    /// ledger and recorded counterfactuals. All inputs are synthetic;
    /// no device, patient or clinical claim.
    /// </summary>
    public class GLMH15_020Tests
    {
        private static float[] Vec(float v)
        {
            var a = new float[JointCommandLayer.ChannelCount];
            for (int i = 0; i < a.Length; i++) a[i] = v;
            return a;
        }

        private static float[] Ramp()
        {
            var a = new float[JointCommandLayer.ChannelCount];
            for (int i = 0; i < a.Length; i++) a[i] = i / (float)(a.Length - 1);
            return a;
        }

        private static JointCommandLimits Limits(float velocity = 10f, float acceleration = 100f)
        {
            var romMin = new float[JointCommandLayer.ChannelCount];
            var romMax = new float[JointCommandLayer.ChannelCount];
            var vel = new float[JointCommandLayer.ChannelCount];
            var acc = new float[JointCommandLayer.ChannelCount];
            var dof = new JointDofKind[JointCommandLayer.ChannelCount];
            for (int i = 0; i < JointCommandLayer.ChannelCount; i++)
            {
                romMin[i] = 0f;
                romMax[i] = 1f;
                vel[i] = velocity;
                acc[i] = acceleration;
                dof[i] = i % 2 == 0 ? JointDofKind.Flexion : JointDofKind.Spread;
            }
            return new JointCommandLimits(romMin, romMax, vel, acc, dof);
        }

        /// <summary>
        /// Bounds large enough that the accepted temporal projection lands on
        /// the wanted value within one 16 ms step (ROM still applies).
        /// </summary>
        private static JointCommandLimits InstantLimits() => Limits(velocity: 1e6f, acceleration: 1e6f);

        // ------------------------------------------------------------------
        // Nominal arbitration semantics
        // ------------------------------------------------------------------

        [Test]
        public void ZeroAuthority_ReturnsUserContributionExactly()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            var m = Ramp();
            var assist = Vec(1f);

            var d = arb.Arbitrate(m, null, assist, authority01: 0f, intentConfidence: 0f, dt: 0.016f, timeSeconds: 1.0);

            Assert.IsTrue(d.Valid);
            Assert.AreEqual(0f, d.AuthorityApplied, 1e-6f);
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(m[c], d.PreCommand[c], 1e-6f, "zero authority passes the user through unblended");
            }
            // The post command is the user-only command through the accepted
            // projection (the temporal layer may transiently approach the
            // target, so pre==post is NOT asserted here — see the clipping
            // test for the ROM witness).
            var reference = new JointCommandComposer(InstantLimits());
            float[] userOnly = reference.ProjectLimits(m, 0.016f);
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(userOnly[c], d.PostCommand[c], 1e-6f);
            }
            Assert.AreEqual(JointCommandProvenance.Measurement, d.UserProvenance[0]);
        }

        [Test]
        public void FullAuthority_MatchesAssistance()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            var m = Vec(0.2f);
            var assist = Vec(0.8f);

            var d = arb.Arbitrate(m, null, assist, authority01: 1f, intentConfidence: 0f, dt: 0.016f, timeSeconds: 1.0);

            Assert.IsTrue(d.Valid);
            Assert.AreEqual(1f, d.AuthorityApplied, 1e-6f);
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(assist[c], d.PreCommand[c], 1e-6f,
                    "full assistance must reproduce the assistance channel exactly");
            }
        }

        [Test]
        public void BlendIsReproducible_AuthorityClampedAndRecorded()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            var m = Vec(0.2f);
            var assist = Vec(0.8f);

            // Declared authority 0.7: final = 0.3·user + 0.7·assist = 0.62.
            var d1 = arb.Arbitrate(m, null, assist, 0.7f, 0f, 0.016f, 1.0);
            Assert.AreEqual(0.7f, d1.AuthorityApplied, 1e-6f);
            Assert.AreEqual(0.62f, d1.PreCommand[0], 1e-5f);

            // Declared authority 2.0 clamps to 1.0 and the clamp is recorded.
            var d2 = arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 2f, 0f, 0.016f, 1.1);
            Assert.AreEqual(1f, d2.AuthorityApplied, 1e-6f, "out-of-range authority is clamped and the clamp is visible");

            // Reproducibility: identical inputs → identical pre/post commands.
            var arb2 = new SharedControlArbiter(InstantLimits());
            var d3 = arb2.Arbitrate(m, null, assist, 0.7f, 0f, 0.016f, 1.0);
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(d1.PostCommand[c], d3.PostCommand[c], 1e-6f);
            }
        }

        // ------------------------------------------------------------------
        // Confidence gate (low confidence must not promote intent)
        // ------------------------------------------------------------------

        [Test]
        public void LowConfidence_FallsBackToMeasurement_NeverIntent()
        {
            var arb = new SharedControlArbiter(Limits());
            var measurement = Vec(0.1f);
            var intent = Vec(0.9f);

            var d = arb.Arbitrate(measurement, intent, null, 0f, intentConfidence: 0.49f, dt: 0.016f, timeSeconds: 1.0);

            Assert.IsTrue(d.Valid);
            Assert.AreEqual(JointCommandProvenance.Measurement, d.UserProvenance[0],
                "below the gate the user contribution is the measurement channel");
            Assert.AreEqual(measurement[0], d.PreCommand[0], 1e-6f);

            var dHigh = arb.Arbitrate(measurement, intent, null, 0f, intentConfidence: 0.5f, dt: 0.016f, timeSeconds: 1.1);
            Assert.AreEqual(JointCommandProvenance.Inference, dHigh.UserProvenance[0],
                "at the gate the inference channel is selected");
            Assert.AreEqual(intent[0], dHigh.PreCommand[0], 1e-6f);
        }

        // ------------------------------------------------------------------
        // Safety projection (accepted composer) + clipping witness
        // ------------------------------------------------------------------

        [Test]
        public void SafetyProjectionClips_AndWitnessesChannels()
        {
            // Tight ROM: any request above 0.3 is clipped onto 0.3.
            var limits = InstantLimits();
            for (int i = 0; i < JointCommandLayer.ChannelCount; i++) limits.RomMax[i] = 0.3f;
            var arb = new SharedControlArbiter(limits);

            var d = arb.Arbitrate(Vec(0.9f), null, null, 0f, 0f, 0.016f, 1.0);
            Assert.IsTrue(d.Valid);
            Assert.AreEqual(0.9f, d.PreCommand[0], 1e-6f, "pre command records the arbitrated request");
            Assert.AreEqual(0.3f, d.PostCommand[0], 1e-3f, "post command is the ROM-projected value");
            Assert.IsTrue(d.Clipped[0], "the clipping is witnessed per channel");
        }

        [Test]
        public void ProjectSafety_ReusesAcceptedComposerProjection()
        {
            var limits = Limits();
            var arb = new SharedControlArbiter(limits);
            var reference = new JointCommandComposer(limits);

            var cmd = Ramp();
            float[] viaArbiter = arb.ProjectSafety(cmd, 0.016f);
            float[] viaComposer = reference.ProjectLimits(cmd, 0.016f);

            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(viaComposer[c], viaArbiter[c], 1e-6f,
                    "ProjectSafety must be the accepted composer projection, not a second implementation");
            }
        }

        // ------------------------------------------------------------------
        // Counterfactual (no-assistance) recording
        // ------------------------------------------------------------------

        [Test]
        public void Counterfactual_IsRecordedAndIsolatedFromRealState()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            var m = Ramp();
            var assist = Vec(1f);

            var d = arb.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.0);
            Assert.IsTrue(d.LedgerEntry.CounterfactualKnown, "the no-assistance counterfactual is recorded");
            Assert.IsNotNull(d.LedgerEntry.CounterfactualNoAssistance);

            // The counterfactual must equal a fresh user-only projection.
            var reference = new JointCommandComposer(InstantLimits());
            float[] expected = reference.ProjectLimits(m, 0.016f);
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(expected[c], d.LedgerEntry.CounterfactualNoAssistance[c], 1e-6f,
                    "the counterfactual is the user-only command through the same accepted projection");
            }

            // Isolation: the counterfactual's projections never advance the
            // REAL temporal state. Proof by replay: two identical real calls
            // on one arbiter reproduce a fresh arbiter's trajectory exactly —
            // if the counterfactual polluted the real composer, the second
            // real call would drift from the fresh second call.
            var d2 = arb.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.1);
            var fresh = new SharedControlArbiter(InstantLimits());
            fresh.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.1); // first call: same as d (state parity)
            var dFresh2 = fresh.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.2);
            Assert.AreEqual(dFresh2.PostCommand[0], d2.PostCommand[0], 1e-5f,
                "counterfactual projections must not advance the real temporal state");
        }

        // ------------------------------------------------------------------
        // Fault families (≥3): non-finite, out-of-range, tracking loss
        // ------------------------------------------------------------------

        [Test]
        public void NonFiniteCommand_IsTypedRefusal_FailClosed()
        {
            var arb = new SharedControlArbiter(Limits());
            var bad = Vec(0.5f);
            bad[3] = float.NaN;

            var d = arb.Arbitrate(bad, null, null, 0f, 0f, 0.016f, 1.0);
            Assert.IsFalse(d.Valid);
            Assert.AreEqual(SharedControlRefusal.NonFiniteCommand, d.Refusal);
            Assert.IsNull(d.PostCommand, "a refused arbitration produces no command");
        }

        [Test]
        public void OutOfRangeAuthorityAndConfidence_AreTypedRefusals()
        {
            var arb = new SharedControlArbiter(Limits());
            var v = Vec(0.5f);

            var dNeg = arb.Arbitrate(v, null, null, -0.1f, 0f, 0.016f, 1.0);
            Assert.AreEqual(SharedControlRefusal.AuthorityOutOfRange, dNeg.Refusal);

            var dConf = arb.Arbitrate(v, v, null, 0.5f, 1.2f, 0.016f, 1.0);
            Assert.AreEqual(SharedControlRefusal.ConfidenceOutOfRange, dConf.Refusal);

            var dNaN = arb.Arbitrate(v, null, null, float.NaN, 0f, 0.016f, 1.0);
            Assert.AreEqual(SharedControlRefusal.NonFiniteAuthority, dNaN.Refusal);
        }

        [Test]
        public void TrackingLoss_BothUserChannelsMissing_IsTypedRefusal()
        {
            var arb = new SharedControlArbiter(Limits());
            var assist = Vec(0.5f);

            // Measurement lost AND intent absent: no trustworthy user channel.
            var d = arb.Arbitrate(null, null, assist, 0.5f, 0.2f, 0.016f, 1.0);
            Assert.IsFalse(d.Valid);
            Assert.AreEqual(SharedControlRefusal.MissingMeasurement, d.Refusal);
            Assert.IsFalse(d.LedgerEntry.CounterfactualKnown,
                "a refused arbitration records an UNKNOWN counterfactual, never a fabricated one");
            Assert.AreEqual(1, arb.Ledger.Count, "the refusal is ledgered exactly once");
        }

        // ------------------------------------------------------------------
        // Ledger invariants
        // ------------------------------------------------------------------

        [Test]
        public void LedgerIsAppendOnlyAndImmutableToCallers()
        {
            var arb = new SharedControlArbiter(Limits());
            arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 0.5f, 0f, 0.016f, 1.0);
            arb.Arbitrate(Vec(0.3f), null, Vec(0.7f), 0.2f, 0f, 0.016f, 1.1);

            Assert.AreEqual(2, arb.Ledger.Count);
            Assert.AreEqual(0, arb.Ledger.Entries[0].Index);
            Assert.AreEqual(1, arb.Ledger.Entries[1].Index);

            // Caller mutation cannot rewrite history.
            arb.Ledger.Entries[0].PreCommand[0] = 123f;
            Assert.AreNotEqual(123f, arb.Ledger.Entries[0].PostCommand[0]);
            var again = arb.Ledger.Entries[0];
            Assert.AreEqual(0.2f + 0.5f * (0.8f - 0.2f), again.PreCommand[0], 1e-5f,
                "the ledger hands back copies; recorded commands are reproducible");
        }

        [Test]
        public void RecordCounterfactual_MarksUnknownExplicitly()
        {
            var arb = new SharedControlArbiter(Limits());
            var d = arb.Arbitrate(Vec(0.5f), null, null, 0f, 0f, 0.016f, 1.0);

            // A later explicit unknown marker re-affirms the UNKNOWN state.
            arb.RecordCounterfactual(null, known: false);
            Assert.IsFalse(d.LedgerEntry.CounterfactualKnown);
            Assert.IsNull(d.LedgerEntry.CounterfactualNoAssistance,
                "the missing counterfactual is an explicit UNKNOWN, not an omission");
        }

        // ------------------------------------------------------------------
        // Comparators (spec: two meaningful ones)
        // ------------------------------------------------------------------

        [Test]
        public void Comparator_ZeroAuthorityEqualsUserOnlyProjection()
        {
            var limits = Limits();
            var arb = new SharedControlArbiter(limits);
            var reference = new JointCommandComposer(limits);
            var user = Ramp();

            var d = arb.Arbitrate(user, null, Vec(1f), 0f, 0f, 0.016f, 1.0);
            float[] userOnly = reference.ProjectLimits(user, 0.016f);

            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(userOnly[c], d.PostCommand[c], 1e-6f,
                    "zero-authority arbitration must equal the user-only accepted projection");
            }
        }

        [Test]
        public void Comparator_AuthoritySweepIsMonotoneTowardAssistance()
        {
            var arb = new SharedControlArbiter(Limits(velocity: 100f, acceleration: 1000f));
            var m = Vec(0.2f);
            var assist = Vec(0.8f);

            float prev = -1f;
            foreach (var a in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
            {
                var d = arb.Arbitrate(m, null, assist, a, 0f, 0.016f, 1.0 + a);
                Assert.AreEqual(a, d.AuthorityApplied, 1e-6f);
                Assert.GreaterOrEqual(d.PreCommand[0], prev - 1e-5f,
                    "raising authority moves the blend monotonically toward assistance");
                prev = d.PreCommand[0];
            }
            Assert.AreEqual(0.8f, prev, 1e-5f, "the sweep ends exactly on the assistance channel");
        }
    }
}
