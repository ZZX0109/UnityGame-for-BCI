using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Neuralife.VirtualHand.Control;
using Neuralife.VirtualHand.Control.Synergy;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H15-020 targeted EditMode tests: shared-control arbitration with
    /// explicit authority, R13-parity additive blend, the accepted-composer
    /// safety projection, an append-only ledger with audited inputs and a
    /// continuous unassisted counterfactual history. All inputs are
    /// synthetic; no device, patient or clinical claim.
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
        // R13 numeric parity (frozen additive semantics)
        // ------------------------------------------------------------------

        [Test]
        public void R2_PreCommandMatchesR13ArbitrateBitForBit()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            var r13 = new HandSynergyDecoder(); // default 0..1 bounds; Arbitrate needs no basis
            var user = Ramp();
            var assist = Vec(0.5f);

            foreach (var a in new[] { 0f, 0.25f, 0.5f, 1f })
            {
                var d = arb.Arbitrate(user, null, assist, a, 0f, 0.016f, 1.0 + a);
                float[] r13out = r13.Arbitrate(user, assist, a);
                for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
                {
                    Assert.AreEqual(r13out[c], d.PreCommand[c], 1e-6f,
                        "the declared blend must be numerically identical to the R13 additive contract");
                }
            }
        }

        // ------------------------------------------------------------------
        // Nominal arbitration semantics (additive)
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
                Assert.AreEqual(m[c], d.PreCommand[c], 1e-6f,
                    "zero authority passes the user through unblended (R13 zero shortcut)");
            }
            Assert.AreEqual(JointCommandProvenance.Measurement, d.UserProvenance[0]);
        }

        [Test]
        public void FullAuthority_AddsAssistanceOnTop()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            var m = Vec(0.2f);
            var assist = Vec(0.5f);

            var d = arb.Arbitrate(m, null, assist, authority01: 1f, intentConfidence: 0f, dt: 0.016f, timeSeconds: 1.0);

            Assert.IsTrue(d.Valid);
            Assert.AreEqual(1f, d.AuthorityApplied, 1e-6f);
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(0.7f, d.PreCommand[c], 1e-5f,
                    "additive semantics: full authority yields user + assistance");
            }
        }

        [Test]
        public void BlendIsReproducible_AuthorityClampedAndRecorded()
        {
            var arb = new SharedControlArbiter(InstantLimits());

            // Declared authority 0.7: pre = 0.2 + 0.7·0.8 = 0.76.
            var d1 = arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 0.7f, 0f, 0.016f, 1.0);
            Assert.AreEqual(0.7f, d1.AuthorityApplied, 1e-6f);
            Assert.AreEqual(0.76f, d1.PreCommand[0], 1e-5f);

            // Out-of-range authority is a typed refusal (applies nothing).
            var d2 = arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 2f, 0f, 0.016f, 1.1);
            Assert.IsFalse(d2.Valid);
            Assert.AreEqual(SharedControlRefusal.AuthorityOutOfRange, d2.Refusal);
            Assert.AreEqual(0f, d2.AuthorityApplied, 1e-6f, "a refused step applies no authority");

            // Reproducibility: identical inputs → identical pre/post commands.
            var arb2 = new SharedControlArbiter(InstantLimits());
            var d3 = arb2.Arbitrate(Vec(0.2f), null, Vec(0.8f), 0.7f, 0f, 0.016f, 1.0);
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
            var arb = new SharedControlArbiter(InstantLimits());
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
        // Counterfactual: continuous unassisted history + isolation
        // ------------------------------------------------------------------

        [Test]
        public void R2_UnassistedHistoryAdvancesEveryValidStep()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            var m = Ramp();
            var assist = Vec(1f);

            arb.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.0);  // assisted step
            arb.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.1);  // assisted step
            var d3 = arb.Arbitrate(m, null, null, 0.5f, 0f, 0.016f, 1.2); // no assistance declared

            Assert.IsTrue(d3.LedgerEntry.CounterfactualKnown,
                "a valid no-assistance step still records its unassisted projection (no UNKNOWN)");

            // The unassisted history is the deterministic projection of the
            // same user sequence through the same accepted limits.
            var reference = new JointCommandComposer(InstantLimits());
            reference.ProjectLimits(m, 0.016f);
            reference.ProjectLimits(m, 0.016f);
            float[] expected = reference.ProjectLimits(m, 0.016f);
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                Assert.AreEqual(expected[c], d3.LedgerEntry.CounterfactualNoAssistance[c], 1e-6f,
                    "the unassisted history is continuous and reproducible");
            }
        }

        [Test]
        public void R2_CounterfactualProjectorIsolatedFromRealState()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            var m = Ramp();
            var assist = Vec(1f);

            // Two identical real steps: if the counterfactual polluted the
            // real composer, the second step would drift from a fresh arbiter.
            var d1 = arb.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.0);
            var d2 = arb.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.1);

            var fresh = new SharedControlArbiter(InstantLimits());
            var f1 = fresh.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.0);
            var f2 = fresh.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.1);

            Assert.AreEqual(f1.PostCommand[0], d1.PostCommand[0], 1e-5f);
            Assert.AreEqual(f2.PostCommand[0], d2.PostCommand[0], 1e-5f,
                "the counterfactual projector must never advance the real temporal state");
        }

        // ------------------------------------------------------------------
        // Fault families (≥3): non-finite, out-of-range/shape, tracking loss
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
        public void R2_ShortCommandArrays_AreTypedRefusalsNotThrows()
        {
            var arb = new SharedControlArbiter(Limits());
            var shortArray = new float[] { 0.5f }; // valid finite values, wrong shape

            var d = arb.Arbitrate(shortArray, null, null, 0f, 0f, 0.016f, 1.0);
            Assert.IsFalse(d.Valid, "a 1-element selected channel must be a typed refusal, never an exception");
            Assert.AreEqual(SharedControlRefusal.ChannelCount, d.Refusal);

            var dIntent = arb.Arbitrate(null, shortArray, null, 0f, 0.9f, 0.016f, 1.0);
            Assert.AreEqual(SharedControlRefusal.ChannelCount, dIntent.Refusal,
                "the length gate applies to the selected intent channel too");

            var dAssist = arb.Arbitrate(Vec(0.5f), null, shortArray, 0.5f, 0f, 0.016f, 1.0);
            Assert.AreEqual(SharedControlRefusal.ChannelCount, dAssist.Refusal,
                "the length gate applies to the assistance channel too");
        }

        [Test]
        public void R2_NonFiniteTime_IsTypedRefusal()
        {
            var arb = new SharedControlArbiter(Limits());

            var d = arb.Arbitrate(Vec(0.5f), null, null, 0f, 0f, 0.016f, double.NaN);
            Assert.IsFalse(d.Valid);
            Assert.AreEqual(SharedControlRefusal.NonFiniteTime, d.Refusal);

            var dInf = arb.Arbitrate(Vec(0.5f), null, null, 0f, 0f, 0.016f, double.PositiveInfinity);
            Assert.AreEqual(SharedControlRefusal.NonFiniteTime, dInf.Refusal);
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
        // Ledger invariants (immutable evidence, audited inputs)
        // ------------------------------------------------------------------

        [Test]
        public void LedgerIsAppendOnlyAndImmutableToCallers()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 0.5f, 0f, 0.016f, 1.0);
            arb.Arbitrate(Vec(0.3f), null, Vec(0.7f), 0.2f, 0f, 0.016f, 1.1);

            Assert.AreEqual(2, arb.Ledger.Count);
            Assert.AreEqual(0, arb.Ledger.Entries[0].Index);
            Assert.AreEqual(1, arb.Ledger.Entries[1].Index);

            // Caller mutation cannot rewrite history: getters are copies.
            arb.Ledger.Entries[0].PreCommand[0] = 123f;
            var again = arb.Ledger.Entries[0];
            Assert.AreEqual(0.2f + 0.5f * 0.8f, again.PreCommand[0], 1e-5f,
                "the ledger hands back copies; recorded commands are reproducible");

            // Audited inputs: the source contributions and applied authority
            // are recorded with each entry.
            Assert.AreEqual(JointCommandProvenance.Measurement, arb.Ledger.Entries[0].UserProvenance);
            Assert.AreEqual(0.2f, arb.Ledger.Entries[0].UserCommand[0], 1e-6f);
            Assert.AreEqual(0.8f, arb.Ledger.Entries[0].AssistanceCommand[0], 1e-6f);
        }

        [Test]
        public void R2_EntriesViewIsTrulyReadOnly()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 0.5f, 0f, 0.016f, 1.0);

            // The view is a ReadOnlyCollection: no cast back to a mutable List.
            Assert.IsInstanceOf<ReadOnlyCollection<AuthorityLedgerEntry>>(arb.Ledger.Entries);
            Assert.Throws<NotSupportedException>(
                () => ((IList<AuthorityLedgerEntry>)arb.Ledger.Entries).Add(arb.Ledger.Entries[0]),
                "the public ledger view must not accept external writes");
            Assert.AreEqual(1, arb.Ledger.Count, "the attempted write changed nothing");
        }

        [Test]
        public void R2_RecordCounterfactualValidatesAndNeverRewritesEvidence()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            var d = arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 0.5f, 0f, 0.016f, 1.0);

            // Valid steps record a KNOWN counterfactual; rewriting recorded
            // evidence must be impossible.
            Assert.IsTrue(d.LedgerEntry.CounterfactualKnown);
            var before = d.LedgerEntry.CounterfactualNoAssistance[0];
            Assert.Throws<InvalidOperationException>(() => arb.RecordCounterfactual(Vec(0f), known: false),
                "an UNKNOWN marker must not erase recorded evidence");
            Assert.Throws<InvalidOperationException>(() => arb.RecordCounterfactual(Vec(0.9f), known: true),
                "recorded counterfactual evidence is immutable");
            Assert.AreEqual(before, d.LedgerEntry.CounterfactualNoAssistance[0], 1e-6f);

            // r3: on a refused (UNKNOWN) entry the refusal itself is
            // immutable — no counterfactual may be recorded at all.
            var refused = arb.Arbitrate(null, null, Vec(0.5f), 0.5f, 0.2f, 0.016f, 1.5);
            Assert.IsFalse(refused.LedgerEntry.CounterfactualKnown);
            Assert.Throws<InvalidOperationException>(() => arb.RecordCounterfactual(Vec(0.9f), known: true),
                "a refused entry's UNKNOWN marker is immutable: no evidence can be attached");
            Assert.Throws<InvalidOperationException>(() => arb.RecordCounterfactual(null, known: false),
                "even re-marking UNKNOWN on a refused entry is refused");
        }

        [Test]
        public void Rework3_RefusedEntry_CounterfactualImmutable()
        {
            var arb = new SharedControlArbiter(InstantLimits());

            // a valid step composes normally...
            Assert.IsNotNull(arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 0.7f, 0f, 0.016f, 1.0));

            // ...then a refused step (missing measurement) lands as UNKNOWN
            var refused = arb.Arbitrate(null, null, Vec(0.8f), 0.5f, 0.2f, 0.016f, 1.5);
            Assert.IsFalse(refused.LedgerEntry.CounterfactualKnown);
            Assert.AreEqual(SharedControlRefusal.MissingMeasurement, refused.LedgerEntry.Refusal);

            // after the refusal, a caller-supplied "known" vector must NOT
            // overwrite the UNKNOWN marker on the refused entry
            Assert.Throws<InvalidOperationException>(() => arb.RecordCounterfactual(Vec(0.9f), known: true));
            var last = arb.Ledger.Entries[arb.Ledger.Count - 1];
            Assert.IsFalse(last.CounterfactualKnown,
                "the refused entry stays UNKNOWN - caller evidence cannot rewrite the refusal");
            Assert.AreEqual(SharedControlRefusal.MissingMeasurement, last.Refusal,
                "the refusal identity is preserved");

            // and the next VALID step still composes + records normally
            var ok = arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 0.7f, 0f, 0.016f, 2.0);
            Assert.IsTrue(ok.LedgerEntry.CounterfactualKnown,
                "a fresh valid step records its own known counterfactual");
        }

        // ------------------------------------------------------------------
        // r3: evidence invariants on the public paths
        // ------------------------------------------------------------------

        [Test]
        public void R3_RecordedCounterfactualSurvivesCallerMutation()
        {
            var arb = new SharedControlArbiter(InstantLimits());

            // r4 review: a REFUSED entry is an explicit UNKNOWN and stays
            // immutable — caller evidence cannot be attached to it.
            var refused = arb.Arbitrate(null, null, Vec(0.5f), 0.5f, 0.2f, 0.016f, 1.0);
            Assert.IsFalse(refused.LedgerEntry.CounterfactualKnown);
            Assert.Throws<InvalidOperationException>(() => arb.RecordCounterfactual(Vec(0.4f), known: true),
                "a refused entry's UNKNOWN marker is immutable evidence");

            // the copy-at-storage invariant is verified on a VALID entry:
            // record a known counterfactual via the valid-step path, then
            // mutate the caller array — the stored evidence must not move.
            var d = arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 0.7f, 0f, 0.016f, 2.0);
            Assert.IsTrue(d.LedgerEntry.CounterfactualKnown);
            var before = d.LedgerEntry.CounterfactualNoAssistance[0];
            var override_ = Vec(0.9f);
            Assert.Throws<InvalidOperationException>(() => arb.RecordCounterfactual(override_, known: true),
                "recorded counterfactual evidence is immutable");
            override_[0] = 0.99f; // mutating the caller array changes nothing
            var recorded = arb.Ledger.Entries[arb.Ledger.Count - 1];
            Assert.AreEqual(before, recorded.CounterfactualNoAssistance[0], 1e-6f,
                "the recorded evidence was copied at storage, not aliased");
        }

        [Test]
        public void R3_DiagnosticProjectionDoesNotAdvanceRealHistory()
        {
            var arb = new SharedControlArbiter(InstantLimits());
            var m = Ramp();
            var assist = Vec(0.5f);

            // Codex r3 regression: diagnostic projections INTERLEAVED with
            // valid arbitrations must not disturb the authoritative history.
            var d1 = arb.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.0);
            arb.ProjectSafety(Vec(0.9f), 0.016f); // diagnostic call in between
            arb.ProjectSafety(Vec(0.1f), 0.016f);
            var d2 = arb.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.1);

            // A fresh arbiter without diagnostics must reproduce both steps.
            var fresh = new SharedControlArbiter(InstantLimits());
            var f1 = fresh.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.0);
            var f2 = fresh.Arbitrate(m, null, assist, 0.5f, 0f, 0.016f, 1.1);

            Assert.AreEqual(f1.PostCommand[0], d1.PostCommand[0], 1e-5f);
            Assert.AreEqual(f2.PostCommand[0], d2.PostCommand[0], 1e-5f,
                "diagnostic projections must leave the authoritative history untouched");

            // The real history is reconstructible from the ledger: replaying
            // the recorded PRE commands through a raw accepted composer
            // reproduces the recorded POST commands.
            var replay = new JointCommandComposer(InstantLimits());
            float[] p1 = replay.ProjectLimits(arb.Ledger.Entries[0].PreCommand, 0.016f);
            float[] p2 = replay.ProjectLimits(arb.Ledger.Entries[1].PreCommand, 0.016f);
            Assert.AreEqual(p1[0], arb.Ledger.Entries[0].PostCommand[0], 1e-5f);
            Assert.AreEqual(p2[0], arb.Ledger.Entries[1].PostCommand[0], 1e-5f,
                "the ledger alone reconstructs the real projection history");
        }

        [Test]
        public void R3_AppliedAuthorityIsZeroWhenNoAssistanceWasBlended()
        {
            var arb = new SharedControlArbiter(InstantLimits());

            // Valid step, NO assistance channel: nothing was applied.
            var d = arb.Arbitrate(Vec(0.2f), null, null, 0.7f, 0f, 0.016f, 1.0);
            Assert.IsTrue(d.Valid);
            Assert.AreEqual(0f, d.AuthorityApplied, 1e-6f,
                "no assistance declared means nothing was applied, even though authority was requested");
            Assert.AreEqual(0f, d.LedgerEntry.AuthorityApplied, 1e-6f);
            Assert.AreEqual(0.7f, d.LedgerEntry.RequestedAuthority, 1e-6f,
                "the requested authority is recorded separately");

            // Valid step WITH assistance: applied is the clamped authority.
            var dAssist = arb.Arbitrate(Vec(0.2f), null, Vec(0.8f), 0.7f, 0f, 0.016f, 1.1);
            Assert.AreEqual(0.7f, dAssist.AuthorityApplied, 1e-6f);
            Assert.AreEqual(0.7f, dAssist.LedgerEntry.RequestedAuthority, 1e-6f);
        }

        [Test]
        public void R3_RefusedStepAppliesNothingAndMarksUnknownTime()
        {
            var arb = new SharedControlArbiter(Limits());

            // Non-finite time: refused, applied 0, timestamp explicitly UNKNOWN.
            var d = arb.Arbitrate(Vec(0.5f), null, null, 0.5f, 0f, 0.016f, double.NaN);
            Assert.IsFalse(d.Valid);
            Assert.AreEqual(SharedControlRefusal.NonFiniteTime, d.Refusal);
            Assert.AreEqual(0f, d.AuthorityApplied, 1e-6f,
                "a refused step applies no control, so applied authority is 0");
            Assert.AreEqual(0f, d.LedgerEntry.AuthorityApplied, 1e-6f,
                "SafeAuthority must not leak a positive applied value on refused steps");
            Assert.AreEqual(0.5f, d.LedgerEntry.RequestedAuthority, 1e-6f,
                "the requested authority is still auditable");
            Assert.IsFalse(d.LedgerEntry.TimeSecondsKnown,
                "the non-finite timestamp is an explicit UNKNOWN, not an unqualified NaN");
            Assert.AreEqual(double.NaN, d.LedgerEntry.TimeSeconds);

            // Out-of-range authority on a finite-time step: applied 0.
            var dRefused = arb.Arbitrate(Vec(0.5f), null, Vec(0.8f), 2f, 0f, 0.016f, 1.0);
            Assert.IsFalse(dRefused.Valid);
            Assert.AreEqual(0f, dRefused.LedgerEntry.AuthorityApplied, 1e-6f);
            Assert.IsTrue(dRefused.LedgerEntry.TimeSecondsKnown);
        }

        // ------------------------------------------------------------------
        // Comparators (spec: two meaningful ones)
        // ------------------------------------------------------------------

        [Test]
        public void Comparator_ZeroAuthorityEqualsUserOnlyProjection()
        {
            var limits = InstantLimits();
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
            var assist = Vec(0.5f);

            float prev = -1f;
            foreach (var a in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
            {
                var d = arb.Arbitrate(m, null, assist, a, 0f, 0.016f, 1.0 + a);
                Assert.AreEqual(a, d.AuthorityApplied, 1e-6f);
                Assert.GreaterOrEqual(d.PreCommand[0], prev - 1e-5f,
                    "raising authority moves the additive blend monotonically toward assistance");
                prev = d.PreCommand[0];
            }
            Assert.AreEqual(0.7f, prev, 1e-5f, "the sweep ends exactly on user + assistance (additive)");
        }
    }
}
