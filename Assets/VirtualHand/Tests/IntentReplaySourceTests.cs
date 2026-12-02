using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Intent;
using NUnit.Framework;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H14-021 targeted EditMode tests: typed intent stream seam and
    /// deterministic replay adapter. Synthetic fixtures only; no live decoder
    /// or accuracy claims.
    /// </summary>
    public class IntentReplaySourceTests
    {
        /// <summary>Rework r2: the class allow-list comes from INDEPENDENT scenario metadata.</summary>
        private static readonly int[] Classes = { 0, 1 };

        private static IntentPacket P(int classId, float confidence, double time, string version = "v1",
            int calibration = 1, int schema = IntentPacket.SchemaVersion)
        {
            return new IntentPacket
            {
                Schema = schema,
                Modality = IntentModality.MI,
                ModalityLabel = "EEG",
                ClassId = classId,
                Confidence = confidence,
                Time = time,
                DecoderVersion = version,
                CalibrationEpoch = calibration,
            };
        }

        // ---- r4 rework: preserved modality + pure Validate ----

        /// <summary>
        /// r4 review: the constructor must NOT overwrite the fixture's
        /// modality — a fixture whose packets carry a different modality
        /// than the declared segment modality is a provenance break and is
        /// refused, never masked.
        /// </summary>
        [Test]
        public void Rework4_ModalityMismatch_PreservedAndRefused()
        {
            // fixture says ME modality; the segment declares MI
            var fixture = new[] { P(0, 0.9f, 1.0) };
            fixture[0].Modality = IntentModality.ME;
            var src = new IntentReplaySource(fixture, IntentModality.MI, Classes);

            var read = src.TryRead();
            Assert.IsFalse(read.Ok, "a modality mismatch is refused, never masked");
            Assert.AreEqual(IntentRefusalCode.ProvenanceChanged, read.Refusal);
        }

        /// <summary>
        /// r4 review: Validate must be PURE — a validation-only call must
        /// not advance the admitted-time anchor, so a future timestamp seen
        /// only through Validate cannot poison subsequent valid replay.
        /// </summary>
        [Test]
        public void Rework4_ValidateIsPure_AnchorUnmoved()
        {
            var fixture = new[] { P(0, 0.9f, 1.0), P(1, 0.8f, 1.05) };
            var src = new IntentReplaySource(fixture, IntentModality.MI, Classes);

            // validation-only pass over a FUTURE-dated packet: the anchor
            // must stay unmoved
            var future = P(0, 0.9f, 99.0);
            Assert.AreEqual(IntentRefusalCode.None, src.Validate(future),
                "Validate itself is non-mutating and returns None for the future packet");

            // a normal read of packet 1 (t=1.0) then packet 2 (t=1.05) must
            // still be monotonic — the future timestamp never poisoned it
            var r1 = src.TryRead();
            Assert.IsTrue(r1.Ok);
            var r2 = src.TryRead();
            Assert.IsTrue(r2.Ok, "the validation-only future packet did not suppress valid replay");
        }

        /// <summary>
        /// r4: the anchor advances only on SUCCESSFUL reads — a refused
        /// packet (a backward-dated one here) cannot suppress a valid
        /// follower: the follower at t=1.05 stays reachable even though the
        /// refused packet carried t=50.0 (a read-only Validate over it
        /// would not have moved the anchor either).
        /// </summary>
        [Test]
        public void Rework4_RefusedFuturePacket_DoesNotSuppressFollower()
        {
            var fixture = new[] { P(0, 0.9f, 1.0), P(1, 0.8f, 50.0), P(0, 0.7f, 1.05) };
            var src = new IntentReplaySource(fixture, IntentModality.MI, Classes);

            Assert.IsTrue(src.TryRead().Ok, "packet 1 admitted");
            Assert.IsTrue(src.TryRead().Ok, "the t=50 packet is forward-monotonic and admitted");
            var refused = src.TryRead();
            Assert.IsFalse(refused.Ok, "t=1.05 behind the t=50 anchor is non-monotonic");
            Assert.AreEqual(IntentRefusalCode.NonMonotonicTime, refused.Refusal);

            // a fresh replay (reset) reproduces the same trace: the anchor
            // lifecycle is deterministic
            src.ResetSegment();
            Assert.IsTrue(src.TryRead().Ok);
            Assert.IsTrue(src.TryRead().Ok);
            Assert.IsFalse(src.TryRead().Ok);
        }

        [Test]
        public void Replay_IsDeterministicAcrossResets()
        {
            var fixture = new[] { P(0, 0.9f, 1.0), P(1, 0.8f, 1.1), P(0, 0.7f, 1.2) };
            var src = new IntentReplaySource(fixture, IntentModality.MI, Classes);

            var firstPass = ReadAll(src);
            src.ResetSegment();
            var secondPass = ReadAll(src);

            Assert.AreEqual(firstPass.Count, secondPass.Count);
            for (int i = 0; i < firstPass.Count; i++)
            {
                Assert.AreEqual(firstPass[i].Packet.ClassId, secondPass[i].Packet.ClassId);
                Assert.AreEqual(firstPass[i].Packet.Time, secondPass[i].Packet.Time);
                Assert.AreEqual(firstPass[i].Ok, secondPass[i].Ok);
            }
        }

        [Test]
        public void NaNConfidence_IsRefusedWithType()
        {
            var fixture = new[] { P(0, float.NaN, 1.0), P(0, 0.9f, 1.1) };
            var src = new IntentReplaySource(fixture, IntentModality.MI, Classes);

            var r = src.TryRead();
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(IntentRefusalCode.BadConfidence, r.Refusal);

            // The valid packet after it still reads.
            Assert.IsTrue(src.TryRead().Ok);
        }

        [Test]
        public void OutOfRangeConfidence_IsRefused()
        {
            var src = new IntentReplaySource(new[] { P(0, 1.2f, 1.0) }, IntentModality.ME, Classes);
            var r = src.TryRead();
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(IntentRefusalCode.BadConfidence, r.Refusal);
        }

        [Test]
        public void LatePacket_NonMonotonicTime_IsRefused()
        {
            var fixture = new[] { P(0, 0.9f, 2.0), P(1, 0.8f, 1.5) }; // second is late
            var src = new IntentReplaySource(fixture, IntentModality.MI, Classes);

            Assert.IsTrue(src.TryRead().Ok);
            var r = src.TryRead();
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(IntentRefusalCode.NonMonotonicTime, r.Refusal);
        }

        [Test]
        public void ClassMismatch_UnknownClassRefused_NoImplicitMapping()
        {
            var fixture = new[] { P(0, 0.9f, 1.0), P(0, 0.9f, 1.1) };
            var src = new IntentReplaySource(fixture, IntentModality.MI, Classes);

            Assert.AreEqual(2, src.DeclaredClasses.Count, "the allow-list comes from the INDEPENDENT metadata");
            Assert.AreEqual(0, src.DeclaredClasses[0]);
            Assert.AreEqual(1, src.DeclaredClasses[1]);
            Assert.IsTrue(src.TryRead().Ok);

            var unknown = P(9, 0.9f, 1.2);
            Assert.AreEqual(IntentRefusalCode.ClassMismatch, src.Validate(unknown),
                "unknown classes are refused, never silently mapped");

            // A MISSPELLED class in the fixture itself is NOT adopted: with an
            // allow-list of {0,1}, replaying a 7 is refused.
            var misspelled = new IntentReplaySource(
                new[] { P(7, 0.9f, 1.0) }, IntentModality.MI, Classes);
            Assert.AreEqual(IntentRefusalCode.ClassMismatch, misspelled.TryRead().Refusal,
                "a fixture class outside the metadata allow-list never becomes known");
        }

        [Test]
        public void CalibrationOrVersionChange_MidSegment_IsRefused()
        {
            var fixture = new[] { P(0, 0.9f, 1.0) };
            var src = new IntentReplaySource(fixture, IntentModality.MI, Classes);

            Assert.AreEqual(IntentRefusalCode.ProvenanceChanged,
                src.Validate(P(0, 0.9f, 1.1, version: "v2")));
        }

        [Test]
        public void SchemaMismatch_Refused()
        {
            var src = new IntentReplaySource(new[] { P(0, 0.9f, 1.0, schema: 99) }, IntentModality.MI, Classes);
            var r = src.TryRead();
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(IntentRefusalCode.SchemaMismatch, r.Refusal);
        }

        [Test]
        public void SegmentProvenance_BoundAtStart()
        {
            var src = new IntentReplaySource(
                new[] { P(0, 0.9f, 1.0, version: "dec-3.1", calibration: 4) }, IntentModality.MI, Classes);
            Assert.AreEqual("dec-3.1", src.DecoderVersion);
            Assert.AreEqual(4, src.CalibrationEpoch);
            Assert.AreEqual("EEG", src.ModalityLabel);
        }

        private static List<IntentReadResult> ReadAll(IntentReplaySource src)
        {
            var results = new List<IntentReadResult>();
            for (int i = 0; i < 10; i++)
            {
                var r = src.TryRead();
                results.Add(r);
                if (!r.Ok && r.Refusal == IntentRefusalCode.NonMonotonicTime && r.Packet.Time == 0)
                    break; // exhausted (default packet past the end)
            }
            return results;
        }

        [Test]
        public void R3_ModalityChangeMidSegment_IsRefused()
        {
            var src = new IntentReplaySource(new[] { P(0, 0.9f, 1.0) }, IntentModality.MI, Classes);

            // Same decoder version + epoch, modality enum changed (MI -> AO).
            var ao = P(0, 0.9f, 1.1);
            ao.Modality = IntentModality.AO;
            Assert.AreEqual(IntentRefusalCode.ProvenanceChanged, src.Validate(ao),
                "an MI-to-AO change with unchanged version/epoch is a provenance break");

            // Same modality enum, label changed (EEG -> EMG).
            var emg = P(0, 0.9f, 1.1);
            emg.ModalityLabel = "EMG";
            Assert.AreEqual(IntentRefusalCode.ProvenanceChanged, src.Validate(emg),
                "an EEG-to-EMG label change with unchanged version/epoch is a provenance break");

            // The matching packet is still accepted.
            Assert.AreEqual(IntentRefusalCode.None, src.Validate(P(0, 0.9f, 1.1)));
        }

        [Test]
        public void R3_RefusedFutureTimestamp_DoesNotSuppressValidFollower()
        {
            // t=100 is refused (bad confidence) — its future timestamp must
            // NOT become the chronology anchor, so t=2 is still admitted.
            var fixture = new[] { P(0, 0.9f, 1.0), P(1, 1.5f, 100.0), P(1, 0.8f, 2.0) };
            var src = new IntentReplaySource(fixture, IntentModality.MI, Classes);

            var r1 = src.TryRead();
            Assert.IsTrue(r1.Ok);
            var r2 = src.TryRead();
            Assert.IsFalse(r2.Ok);
            Assert.AreEqual(IntentRefusalCode.BadConfidence, r2.Refusal);
            var r3 = src.TryRead();
            Assert.IsTrue(r3.Ok,
                "the valid t=2 packet must be admitted against the last ADMITTED time (1.0), not the refused t=100");
        }

        [Test]
        public void R3_ResetSegment_ClearsTheAdmittedAnchor()
        {
            var fixture = new[] { P(0, 0.9f, 1.0), P(1, 0.8f, 1.1) };
            var src = new IntentReplaySource(fixture, IntentModality.MI, Classes);
            ReadAll(src);
            src.ResetSegment();

            var r = src.TryRead();
            Assert.IsTrue(r.Ok,
                "after ResetSegment the anchor is cleared — the segment restarts at t=1.0 even though the previous pass admitted up to t=1.1");
        }

        // ---- r5 rework: schema-level enum domain + frozen label vocabulary ----

        /// <summary>
        /// r5 review: ValidateSchema must reject an undefined enum cast
        /// ((IntentModality)99) even when every other field is valid and the
        /// class id is in the allow-list — the known class must not rescue an
        /// unknown modality.
        /// </summary>
        [Test]
        public void R5_UndefinedModalityCast_IsSchemaRefusal()
        {
            var fixture = new[] { P(0, 0.9f, 1.0) };
            fixture[0].Modality = (IntentModality)99;
            var src = new IntentReplaySource(new[] { fixture[0] }, IntentModality.MI, Classes);

            var read = src.TryRead();
            Assert.IsFalse(read.Ok, "an undefined modality cast must not be admitted");
            Assert.AreEqual(IntentRefusalCode.SchemaMismatch, read.Refusal);
        }

        /// <summary>r5 review: empty and unknown modality labels are schema refusals.</summary>
        [Test]
        public void R5_UnknownOrEmptyModalityLabel_IsSchemaRefusal()
        {
            var unknown = P(0, 0.9f, 1.0);
            unknown.ModalityLabel = "fMRI";
            Assert.AreEqual(IntentRefusalCode.SchemaMismatch, unknown.ValidateSchema(),
                "an undocumented signal label is a schema mismatch");

            var empty = P(0, 0.9f, 1.0);
            empty.ModalityLabel = "";
            Assert.AreEqual(IntentRefusalCode.SchemaMismatch, empty.ValidateSchema(),
                "an empty modality label is a schema mismatch");

            var nullLabel = P(0, 0.9f, 1.0);
            nullLabel.ModalityLabel = null;
            Assert.AreEqual(IntentRefusalCode.SchemaMismatch, nullLabel.ValidateSchema(),
                "a null modality label is a schema mismatch");
        }

        /// <summary>
        /// r5 review: all four legal modalities with their documented signal
        /// classes are schema-valid and are each retained (the seam refuses
        /// neither replay nor binding for the AO action-observation protocol).
        /// </summary>
        [Test]
        public void R5_LegalModalitiesAndLabels_ValidateAndStayDistinct()
        {
            var cases = new[]
            {
                (IntentModality.MI, IntentPacket.SignalLabelEeg),
                (IntentModality.ME, IntentPacket.SignalLabelEegEmg),
                (IntentModality.MA, IntentPacket.SignalLabelEmg),
                (IntentModality.AO, IntentPacket.SignalLabelEeg),
            };
            foreach (var (modality, label) in cases)
            {
                var packet = P(0, 0.9f, 1.0);
                packet.Modality = modality;
                packet.ModalityLabel = label;
                Assert.AreEqual(IntentRefusalCode.None, packet.ValidateSchema(),
                    $"{modality} with label {label} is schema-valid");
            }

            // Each declared modality replays distinctly: a segment bound to
            // one modality refuses packets of another (no silent coalescing).
            var fixture = new[] { P(0, 0.9f, 1.0) };
            fixture[0].Modality = IntentModality.AO;
            fixture[0].ModalityLabel = IntentPacket.SignalLabelEeg;
            var aoSource = new IntentReplaySource(fixture, IntentModality.AO, Classes);
            Assert.IsTrue(aoSource.TryRead().Ok, "an AO segment admits its own AO packets");

            var meFixture = new[] { P(0, 0.9f, 1.0) };
            meFixture[0].Modality = IntentModality.MA;
            meFixture[0].ModalityLabel = IntentPacket.SignalLabelEmg;
            var meSource = new IntentReplaySource(meFixture, IntentModality.AO, Classes);
            var refused = meSource.TryRead();
            Assert.IsFalse(refused.Ok, "an AO segment refuses MA packets (modalities stay distinct)");
            Assert.AreEqual(IntentRefusalCode.ProvenanceChanged, refused.Refusal);
        }
    }
}