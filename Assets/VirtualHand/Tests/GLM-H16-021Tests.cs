using System;
using NUnit.Framework;
using Neuralife.VirtualHand.Feedback;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H16-021: typed feedback command seam tests. Scenario matrix
    /// compares null / recording / replay sinks across three fault families
    /// (expired, dose mutation, duplicate id). All clock behavior is injected
    /// and deterministic; no device claims anywhere.
    /// </summary>
    public class GLM_H16_021Tests
    {
        private static FeedbackCommand Cmd(
            string id = "cmd-1",
            FeedbackModality modality = FeedbackModality.Haptic,
            string target = "joint-5",
            double dose = 0.4,
            bool normalized = true,
            string clock = "host-monotonic-clock",
            double timestamp = 10.0,
            double ttl = 5.0,
            string provenance = "FINAL_OUTPUT", string frame = "declared-frame",
            string doseUnit = null)
            => new FeedbackCommand(id, modality, target, dose, normalized,
                clock, timestamp, ttl, provenance, frame, doseUnit);

        private static (FeedbackDispatcher dispatcher, ManualHandClock clock) NewDispatcher(
            params IFeedbackSink[] sinks)
        {
            var clock = new ManualHandClock("host-monotonic-clock");
            clock.Advance(12.0);
            var dispatcher = new FeedbackDispatcher(clock);
            foreach (var sink in sinks) dispatcher.RegisterSink(sink);
            return (dispatcher, clock);
        }

        // ---------- nominal matrix ----------

        [Test]
        public void Nominal_ValidCommand_ReachesModalityMatchingSinks()
        {
            var recording = new RecordingFeedbackSink();
            var hapticOnly = new RecordingFeedbackSink(FeedbackModality.Haptic);
            var nullSink = new NullFeedbackSink();
            var (dispatcher, _) = NewDispatcher(recording, hapticOnly, nullSink);

            var result = dispatcher.Submit(Cmd(modality: FeedbackModality.Visual));
            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(FeedbackRefusal.None, result.Refusal);
            Assert.AreEqual(2, result.SinksNotified,
                "null sink accepts all modalities, haptic-only declines Visual");
            Assert.AreEqual(1, recording.Received.Count);
            Assert.AreEqual(0, hapticOnly.Received.Count);
        }

        [Test]
        public void Nominal_AllFourModalities_Dispatch()
        {
            var recording = new RecordingFeedbackSink();
            var (dispatcher, _) = NewDispatcher(recording);
            foreach (var modality in new[]
                     {
                         FeedbackModality.Visual, FeedbackModality.Haptic,
                         FeedbackModality.Proprioceptive, FeedbackModality.Fes,
                     })
            {
                var result = dispatcher.Submit(Cmd(id: "cmd-" + modality, modality: modality));
                Assert.IsTrue(result.Accepted, modality.ToString());
            }
            Assert.AreEqual(4, recording.Received.Count);
        }

        // ---------- comparator: null sink ----------

        [Test]
        public void Comparator_NullSink_NoSideEffects()
        {
            var (dispatcher, _) = NewDispatcher(new NullFeedbackSink());
            var result = dispatcher.Submit(Cmd());
            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(1, result.SinksNotified);
        }

        // ---------- fault family 1: expiry ----------

        [Test]
        public void FaultExpired_TooOld_Refused()
        {
            var recording = new RecordingFeedbackSink();
            var (dispatcher, clock) = NewDispatcher(recording);
            clock.Advance(20.0); // cmd timestamp 10, ttl 5 -> expired at 15
            var result = dispatcher.Submit(Cmd());
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual(FeedbackRefusal.Expired, result.Refusal);
            Assert.AreEqual(0, recording.Received.Count, "expired commands never reach a sink");
        }

        [Test]
        public void FaultExpired_Boundary_TtlEqualsAge_StillValid()
        {
            var recording = new RecordingFeedbackSink();
            var (dispatcher, clock) = NewDispatcher(recording);
            clock.Advance(15.0); // age exactly 5.0 == ttl: not yet expired
            var result = dispatcher.Submit(Cmd());
            Assert.IsTrue(result.Accepted);
        }

        // ---------- fault family 2: dose mutation ----------

        [Test]
        public void FaultDose_OutOfRangeAndNonFinite_Refused()
        {
            var recording = new RecordingFeedbackSink();
            var (dispatcher, _) = NewDispatcher(recording);

            Assert.AreEqual(FeedbackRefusal.DoseOutOfRange,
                dispatcher.Submit(Cmd(id: "d1", dose: 1.5)).Refusal,
                "normalized dose > 1 refused");
            Assert.AreEqual(FeedbackRefusal.DoseOutOfRange,
                dispatcher.Submit(CapId("d2", dose: -0.1)).Refusal,
                "negative dose refused");
            Assert.AreEqual(FeedbackRefusal.DoseOutOfRange,
                dispatcher.Submit(CapId("d3", dose: double.NaN)).Refusal,
                "NaN dose refused");
            Assert.AreEqual(0, recording.Received.Count);
        }

        private static FeedbackCommand CapId(string id, double dose)
            => Cmd(id: id, dose: dose);

        // ---------- fault family 3: duplicate identity ----------

        [Test]
        public void FaultDuplicate_SameIdRefused_DifferentIdAccepted()
        {
            var recording = new RecordingFeedbackSink();
            var (dispatcher, clock) = NewDispatcher(recording);
            Assert.IsTrue(dispatcher.Submit(Cmd()).Accepted);
            clock.Advance(12.5);

            var duplicate = dispatcher.Submit(Cmd(timestamp: 12.0, ttl: 5.0));
            Assert.IsFalse(duplicate.Accepted);
            Assert.AreEqual(FeedbackRefusal.Duplicate, duplicate.Refusal);

            Assert.IsTrue(dispatcher.Submit(Cmd(id: "cmd-2", timestamp: 12.0)).Accepted);
            Assert.AreEqual(2, recording.Received.Count,
                "replay identity: each accepted id appears exactly once");
        }

        // ---------- remaining refusals ----------

        [Test]
        public void Refusals_UnknownTarget_ClockMismatch()
        {
            var (dispatcher, _) = NewDispatcher();

            Assert.AreEqual(FeedbackRefusal.UnknownBodyTarget,
                dispatcher.Submit(Cmd(target: "elbow-42")).Refusal);
            Assert.AreEqual(FeedbackRefusal.ClockMismatch,
                dispatcher.Submit(Cmd(clock: "other-clock")).Refusal);
            Assert.AreEqual(FeedbackRefusal.ClockMismatch,
                dispatcher.Submit(Cmd(timestamp: 99.0)).Refusal,
                "future timestamps are a clock mismatch");
        }

        // ---------- rework: Codex-identified semantic defects ----------

        [Test]
        public void Rework_EmptyOrNullCommandId_Refused()
        {
            var recording = new RecordingFeedbackSink();
            var (dispatcher, _) = NewDispatcher(recording);

            Assert.IsFalse(dispatcher.Submit(Cmd(id: "")).Accepted, "empty id refused");
            Assert.IsFalse(dispatcher.Submit(Cmd(id: null)).Accepted, "null id refused");
            Assert.AreEqual(0, recording.Received.Count,
                "an unidentifiable command must never reach a sink");
        }

        [Test]
        public void Rework_NonFiniteTtl_RefusedAsExpired()
        {
            var recording = new RecordingFeedbackSink();
            var (dispatcher, _) = NewDispatcher(recording);

            Assert.AreEqual(FeedbackRefusal.Expired,
                dispatcher.Submit(Cmd(id: "t1", ttl: double.NaN)).Refusal,
                "NaN TTL previously bypassed both expiry checks");
            Assert.AreEqual(FeedbackRefusal.Expired,
                dispatcher.Submit(Cmd(id: "t2", ttl: double.PositiveInfinity)).Refusal,
                "+Infinity TTL made commands effectively immortal");
            Assert.AreEqual(0, recording.Received.Count);
        }

        [Test]
        public void Rework_EmptyProvenanceAndFrame_Refused()
        {
            var recording = new RecordingFeedbackSink();
            var (dispatcher, _) = NewDispatcher(recording);

            Assert.IsFalse(dispatcher.Submit(Cmd(id: "p1", provenance: "")).Accepted,
                "empty provenance is unverifiable");
            Assert.IsFalse(dispatcher.Submit(Cmd(id: "p2",
                target: "declared-frame", frame: "")).Accepted,
                "declared-frame target with empty DeclaredFrame refused");
            Assert.AreEqual(0, recording.Received.Count);
        }

        [Test]
        public void Rework_NoSinkRetry_NotConvertedToDuplicate()
        {
            var clock = new ManualHandClock("host-monotonic-clock");
            clock.Advance(12.0);
            var dispatcher = new FeedbackDispatcher(clock);
            // only a Visual sink is registered; Haptic commands have no home

            Assert.AreEqual(FeedbackRefusal.NoSinkForModality,
                dispatcher.Submit(Cmd(id: "retry", modality: FeedbackModality.Haptic)).Refusal);

            // register the missing sink now: the same id must retry cleanly,
            // NOT be refused as Duplicate (the id was never consumed)
            dispatcher.RegisterSink(new RecordingFeedbackSink(FeedbackModality.Haptic));
            Assert.IsTrue(dispatcher.Submit(Cmd(id: "retry",
                modality: FeedbackModality.Haptic, timestamp: 12.0)).Accepted,
                "a refused NoSinkForModality must not consume the command id");
        }

        // ---------- rework round 2: Codex-identified defects ----------

        [Test]
        public void Rework2_WhitespaceOnlyFields_Refused()
        {
            var recording = new RecordingFeedbackSink();
            var (dispatcher, _) = NewDispatcher(recording);

            Assert.AreEqual(FeedbackRefusal.InvalidCommandId,
                dispatcher.Submit(Cmd(id: "   ")).Refusal, "whitespace-only id refused");
            Assert.AreEqual(FeedbackRefusal.InvalidProvenance,
                dispatcher.Submit(Cmd(id: "p", provenance: "   ")).Refusal,
                "whitespace-only provenance refused");
            Assert.AreEqual(0, recording.Received.Count);
        }

        [Test]
        public void Rework2_PreciseRefusalCodes_NotUnknownBodyTarget()
        {
            var (dispatcher, _) = NewDispatcher();

            Assert.AreEqual(FeedbackRefusal.InvalidCommandId,
                dispatcher.Submit(Cmd(id: null)).Refusal, "null id is InvalidCommandId");
            Assert.AreEqual(FeedbackRefusal.InvalidProvenance,
                dispatcher.Submit(Cmd(id: "pp", provenance: null)).Refusal,
                "null provenance is InvalidProvenance");
            Assert.AreEqual(FeedbackRefusal.MissingDeclaredFrame,
                dispatcher.Submit(Cmd(id: "ff", target: "declared-frame", frame: null)).Refusal,
                "declared-frame without a frame is MissingDeclaredFrame");
        }

        [Test]
        public void Rework2_SiDoseRequiresUnit()
        {
            var recording = new RecordingFeedbackSink();
            var (dispatcher, _) = NewDispatcher(recording);

            var siNoUnit = new FeedbackCommand("si1", FeedbackModality.Haptic,
                "joint-5", 2.5, doseNormalized: false,
                "host-monotonic-clock", 10.0, 5.0, "FINAL_OUTPUT", "declared-frame");
            Assert.AreEqual(FeedbackRefusal.DoseUnitMissing,
                dispatcher.Submit(siNoUnit).Refusal,
                "an SI dose without a declared unit is meaningless");

            var siWithUnit = new FeedbackCommand("si2", FeedbackModality.Haptic,
                "joint-5", 2.5, doseNormalized: false,
                "host-monotonic-clock", 10.0, 5.0, "FINAL_OUTPUT", "declared-frame",
                doseUnit: "s");
            Assert.IsTrue(dispatcher.Submit(siWithUnit).Accepted,
                "an SI dose with a declared unit is accepted");
        }

        [Test]
        public void Rework2_ReplayGoesThroughValidation_NoBypass()
        {
            var recording = new RecordingFeedbackSink();
            var clock = new ManualHandClock("host-monotonic-clock");
            clock.Advance(11.0);
            var dispatcher = new FeedbackDispatcher(clock);
            dispatcher.RegisterSink(recording);
            dispatcher.Submit(Cmd(id: "r1", timestamp: 10.0));

            // stale recording replayed into a dispatcher whose clock has moved
            // far beyond the TTL: the validated path must refuse, not bypass
            clock.Advance(100.0);
            var replayDispatcher = new FeedbackDispatcher(clock);
            var replayTarget = new RecordingFeedbackSink();
            replayDispatcher.RegisterSink(replayTarget);

            var replay = new ReplayFeedbackSink(recording.Received);
            var (replayed, refused) = replay.ReplayInto(replayDispatcher);

            Assert.AreEqual(0, replayed);
            Assert.AreEqual(1, refused, "stale replay is refused by the gates");
            Assert.AreEqual(0, replayTarget.Received.Count,
                "no bypass: refused replay never reaches the target sink");
        }

        // ---------- replay identity ----------

        [Test]
        public void Replay_PreservesCommandIdentity_ThroughValidation()
        {
            var recording = new RecordingFeedbackSink();
            var clock = new ManualHandClock("host-monotonic-clock");
            clock.Advance(11.0);
            var dispatcher = new FeedbackDispatcher(clock);
            dispatcher.RegisterSink(recording);
            dispatcher.Submit(Cmd(id: "r1", timestamp: 10.0));
            clock.Advance(11.5);
            dispatcher.Submit(Cmd(id: "r2", timestamp: 10.0, dose: 0.7));

            // replay goes through a validating dispatcher, never around it
            var replayTarget = new RecordingFeedbackSink();
            var replayClock = new ManualHandClock("host-monotonic-clock");
            replayClock.Advance(12.0);
            var replayDispatcher = new FeedbackDispatcher(replayClock);
            replayDispatcher.RegisterSink(replayTarget);

            var replay = new ReplayFeedbackSink(recording.Received);
            var (replayed, refused) = replay.ReplayInto(replayDispatcher);

            Assert.AreEqual(2, replayed);
            Assert.AreEqual(0, refused);
            Assert.AreEqual("r1", replayTarget.Received[0].CommandId);
            Assert.AreEqual("r2", replayTarget.Received[1].CommandId);
            Assert.AreEqual(0.7, replayTarget.Received[1].Dose,
                "replay preserves command payloads verbatim");
        }

        // ---------- rework 3: closed SI-dose unit/range contract ----------

        [Test]
        public void Rework3_InvalidUnit_IsTypedRefused()
        {
            var (dispatcher, _) = NewDispatcher(new RecordingFeedbackSink());

            var result = dispatcher.Submit(Cld(dispatcher, modality: FeedbackModality.Haptic,
                dose: 5.0, unit: "furlongs"));
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual(FeedbackRefusal.DoseUnitNotAllowed, result.Refusal,
                "a non-blank but unknown unit string must be refused, not accepted");
        }

        [Test]
        public void Rework3_UnitNotAllowedForModality_IsRefused()
        {
            var (dispatcher, _) = NewDispatcher(new RecordingFeedbackSink());

            // "mA" is FES-only: a haptic command in milliampere is refused
            var result = dispatcher.Submit(Cld(dispatcher, modality: FeedbackModality.Haptic,
                dose: 5.0, unit: "mA"));
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual(FeedbackRefusal.DoseUnitNotAllowed, result.Refusal);

            // FES physical parameters fail closed entirely (rework 4)
            var fes = dispatcher.Submit(Cld(dispatcher, modality: FeedbackModality.Fes,
                dose: 10.0, unit: "mA"));
            Assert.IsFalse(fes.Accepted);
            Assert.AreEqual(FeedbackRefusal.FesFailClosed, fes.Refusal,
                "FES physical stimulation fails closed until an authorized device contract exists");
        }

        [Test]
        public void Rework3_HugeDose_BeyondUnitBound_IsRefused()
        {
            var (dispatcher, _) = NewDispatcher(new RecordingFeedbackSink());

            // double.MaxValue and friends must not slip through any unit
            foreach (var dose in new[] { double.MaxValue, 61.0, 1e9 })
            {
                var result = dispatcher.Submit(Cld(dispatcher, modality: FeedbackModality.Haptic,
                    dose: dose, unit: "s"));
                Assert.IsFalse(result.Accepted, "dose " + dose);
                Assert.AreEqual(FeedbackRefusal.DoseOutOfRange, result.Refusal, "dose " + dose);
            }

            // boundary is inclusive: exactly 60 s is accepted
            var edge = dispatcher.Submit(Cld(dispatcher, modality: FeedbackModality.Haptic,
                dose: 60.0, unit: "s"));
            Assert.IsTrue(edge.Accepted, edge.Refusal.ToString());
        }

        [Test]
        public void Rework3_ZeroDose_IsRefused_PerContract()
        {
            var (dispatcher, _) = NewDispatcher(new RecordingFeedbackSink());
            var result = dispatcher.Submit(Cld(dispatcher, modality: FeedbackModality.Haptic,
                dose: 0.0, unit: "s"));
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual(FeedbackRefusal.DoseOutOfRange, result.Refusal,
                "the SI range is (0, 60]: a zero-duration dose is not a dose");
        }

        [Test]
        public void Rework3_ProprioceptiveLongerBound_Accepted()
        {
            var (dispatcher, _) = NewDispatcher(new RecordingFeedbackSink());
            var result = dispatcher.Submit(Cld(dispatcher, modality: FeedbackModality.Proprioceptive,
                dose: 120.0, unit: "s"));
            Assert.IsTrue(result.Accepted, result.Refusal.ToString(),
                "proprioceptive allows up to 300 s: 120 s must pass the dose gate");
        }

        // ---------- rework 4: normalized/unit ambiguity + FES fail-closed ----------

        [Test]
        public void Rework4_NormalizedWithPhysicalUnit_IsAmbiguousRefused()
        {
            var (dispatcher, _) = NewDispatcher(new RecordingFeedbackSink());
            var result = dispatcher.Submit(Cmd(id: "rework4-ambig", modality: FeedbackModality.Haptic,
                dose: 0.5, normalized: true, doseUnit: "s"));
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual(FeedbackRefusal.DoseAmbiguous, result.Refusal,
                "a normalized command carrying a physical unit is an ambiguous contract");
        }

        [Test]
        public void Rework4_NormalizedWithArbitraryUnit_IsAmbiguousRefused()
        {
            var (dispatcher, _) = NewDispatcher(new RecordingFeedbackSink());
            var result = dispatcher.Submit(Cmd(id: "rework4-arb", modality: FeedbackModality.Visual,
                dose: 0.5, normalized: true, doseUnit: "banana"));
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual(FeedbackRefusal.DoseAmbiguous, result.Refusal,
                "normalized + arbitrary unit must not bypass the unit gate");
        }

        [Test]
        public void Rework4_NormalizedWithoutUnit_StillAccepted()
        {
            var (dispatcher, _) = NewDispatcher(new RecordingFeedbackSink());
            var result = dispatcher.Submit(Cmd(id: "rework4-clean", modality: FeedbackModality.Haptic,
                dose: 0.5, normalized: true, doseUnit: null));
            Assert.IsTrue(result.Accepted, result.Refusal.ToString(),
                "the clean normalized path is unchanged");
        }

        [Test]
        public void Rework4_FesNormalized_SoftwareOnlyPathStillWorks()
        {
            var (dispatcher, _) = NewDispatcher(new RecordingFeedbackSink());
            var result = dispatcher.Submit(Cmd(id: "rework4-fes-norm", modality: FeedbackModality.Fes,
                dose: 0.3, normalized: true, doseUnit: null));
            Assert.IsTrue(result.Accepted, result.Refusal.ToString(),
                "normalized FES commands are software-only and still dispatch");
        }

        [Test]
        public void Rework4_FesPhysicalSeconds_AlsoFailClosed()
        {
            var (dispatcher, _) = NewDispatcher(new RecordingFeedbackSink());
            var result = dispatcher.Submit(Cmd(id: "rework4-fes-s", modality: FeedbackModality.Fes,
                dose: 5.0, normalized: false, doseUnit: "s"));
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual(FeedbackRefusal.FesFailClosed, result.Refusal,
                "every physical FES command fails closed, not just mA");
        }

        private static FeedbackCommand Cld(FeedbackDispatcher d, FeedbackModality modality, double dose, string unit)
        {
            // helper keeps ids unique per call so the duplicate gate never fires first
            return Cmd(id: "rework3-" + modality + "-" + dose + "-" + unit,
                modality: modality, dose: dose, normalized: false, doseUnit: unit);
        }
    }
}
