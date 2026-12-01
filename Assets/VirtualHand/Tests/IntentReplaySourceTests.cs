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

        [Test]
        public void Replay_IsDeterministicAcrossResets()
        {
            var fixture = new[] { P(0, 0.9f, 1.0), P(1, 0.8f, 1.1), P(0, 0.7f, 1.2) };
            var src = new IntentReplaySource(fixture, IntentModality.MI);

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
            var src = new IntentReplaySource(fixture, IntentModality.MI);

            var r = src.TryRead();
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(IntentRefusalCode.BadConfidence, r.Refusal);

            // The valid packet after it still reads.
            Assert.IsTrue(src.TryRead().Ok);
        }

        [Test]
        public void OutOfRangeConfidence_IsRefused()
        {
            var src = new IntentReplaySource(new[] { P(0, 1.2f, 1.0) }, IntentModality.ME);
            var r = src.TryRead();
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(IntentRefusalCode.BadConfidence, r.Refusal);
        }

        [Test]
        public void LatePacket_NonMonotonicTime_IsRefused()
        {
            var fixture = new[] { P(0, 0.9f, 2.0), P(1, 0.8f, 1.5) }; // second is late
            var src = new IntentReplaySource(fixture, IntentModality.MI);

            Assert.IsTrue(src.TryRead().Ok);
            var r = src.TryRead();
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(IntentRefusalCode.NonMonotonicTime, r.Refusal);
        }

        [Test]
        public void ClassMismatch_UnknownClassRefused_NoImplicitMapping()
        {
            var fixture = new[] { P(0, 0.9f, 1.0), P(7, 0.9f, 1.1) }; // 7 never declared
            var src = new IntentReplaySource(fixture, IntentModality.MI);

            Assert.AreEqual(new[] { 0, 7 }, src.DeclaredClasses, "declared set comes from the fixture");
            Assert.IsTrue(src.TryRead().Ok);

            var unknown = P(9, 0.9f, 1.2);
            Assert.AreEqual(IntentRefusalCode.ClassMismatch, src.Validate(unknown),
                "unknown classes are refused, never silently mapped");
        }

        [Test]
        public void CalibrationOrVersionChange_MidSegment_IsRefused()
        {
            var fixture = new[] { P(0, 0.9f, 1.0) };
            var src = new IntentReplaySource(fixture, IntentModality.MI);

            Assert.AreEqual(IntentRefusalCode.ProvenanceChanged,
                src.Validate(P(0, 0.9f, 1.1, version: "v2")));
        }

        [Test]
        public void SchemaMismatch_Refused()
        {
            var src = new IntentReplaySource(new[] { P(0, 0.9f, 1.0, schema: 99) }, IntentModality.MI);
            var r = src.TryRead();
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(IntentRefusalCode.SchemaMismatch, r.Refusal);
        }

        [Test]
        public void SegmentProvenance_BoundAtStart()
        {
            var src = new IntentReplaySource(
                new[] { P(0, 0.9f, 1.0, version: "dec-3.1", calibration: 4) }, IntentModality.MI);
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
    }
}
