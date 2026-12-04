// GLM-H14-101 targeted EditMode tests: decoder ingestion over the
// ACCEPTED H14-021 seam, low-dimensional display update semantics,
// refusal counting and honest idle provenance. Deterministic, synthetic.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Neuralife.VirtualHand.Intent;
using Neuralife.VirtualHand.H14;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH14101RuntimeTests
    {
        static IntentPacket P(int classId, float confidence, double time, string version = "v1")
        {
            return new IntentPacket
            {
                Schema = IntentPacket.SchemaVersion,
                Modality = IntentModality.MI,
                ModalityLabel = IntentPacket.SignalLabelEeg,
                ClassId = classId,
                Confidence = confidence,
                Time = time,
                DecoderVersion = version,
                CalibrationEpoch = 3,
            };
        }

        /// <summary>A stub IIntentSource over an in-memory packet list.</summary>
        sealed class StubSource : IIntentSource
        {
            readonly IntentPacket[] _packets;
            int _cursor;
            public IReadOnlyList<int> DeclaredClasses { get; }
            public string ModalityLabel => "EEG";
            public string DecoderVersion => "v1";
            public int CalibrationEpoch => 3;

            public StubSource(IntentPacket[] packets, int[] declaredClasses)
            {
                _packets = packets;
                DeclaredClasses = declaredClasses;
            }

            public IntentReadResult TryRead()
            {
                if (_cursor >= _packets.Length)
                    return new IntentReadResult { Ok = false };
                return new IntentReadResult { Ok = true, Packet = _packets[_cursor++] };
            }

            public void ResetSegment() => _cursor = 0;

            public IntentRefusalCode Validate(in IntentPacket packet)
            {
                var code = packet.ValidateSchema();
                if (code != IntentRefusalCode.None) return code;
                foreach (int c in DeclaredClasses)
                    if (c == packet.ClassId) return IntentRefusalCode.None;
                return IntentRefusalCode.ClassMismatch;
            }
        }

        [Test]
        public void DisplayStrengths_EMAAndWinner()
        {
            var src = new StubSource(
                new[]
                {
                    P(1, 0.9f, 1.0),
                    P(1, 0.9f, 2.0),
                    P(2, 0.8f, 3.0),
                },
                new[] { 1, 2, 3 });
            var rt = new GLMH14101Runtime(src, smoothingAlpha: 0.5);
            Assert.AreEqual(3, rt.UpdateDisplay(), "all three packets admitted");

            var d = rt.CurrentDisplay();
            Assert.AreEqual(GLMH14101Provenance.Intent, d.StateProvenance);
            Assert.AreEqual("EEG", d.ModalityLabel);
            Assert.AreEqual("v1", d.DecoderVersion);
            Assert.AreEqual(3, d.CalibrationEpoch);
            // Class 1 saw two admissions (bars: 0.75 then 0.375 after decay),
            // class 2 one (0.5): class 2 wins the latest-boosted bar.
            Assert.AreEqual(2, d.WinnerClassId);
            Assert.AreEqual(0.5, d.Strengths[1], 1e-9);
            Assert.That(d.Strengths[0], Is.LessThan(d.Strengths[1]),
                "the older class-1 bar decayed below the fresh class-2 bar");
        }

        [Test]
        public void RefusedPackets_NeverTouchTheDisplay_ButAreCounted()
        {
            var src = new StubSource(
                new[]
                {
                    P(1, 0.9f, 1.0),
                    P(1, float.NaN, 2.0),   // BadConfidence
                    P(9, 0.9f, 3.0),        // ClassMismatch (not in the allow-list)
                    P(3, 0.7f, 4.0),
                },
                new[] { 1, 2, 3 });
            var rt = new GLMH14101Runtime(src, smoothingAlpha: 1.0);
            Assert.AreEqual(2, rt.UpdateDisplay(), "only the two valid packets admit");

            var counts = rt.RefusalCounts;
            Assert.AreEqual(1, counts[(int)IntentRefusalCode.BadConfidence]);
            Assert.AreEqual(1, counts[(int)IntentRefusalCode.ClassMismatch]);

            var d = rt.CurrentDisplay();
            Assert.AreEqual(3, d.WinnerClassId,
                "the refused packets never touched the display state");
            Assert.AreEqual(0.0, d.Strengths[0], 1e-12,
                "class 1's refused packet contributed nothing");
            Assert.AreEqual(1.0, d.Strengths[2], 1e-12);
        }

        [Test]
        public void IdleDisplay_HasNoWinner_AndHonestProvenance()
        {
            var src = new StubSource(new IntentPacket[0], new[] { 1, 2 });
            var rt = new GLMH14101Runtime(src, smoothingAlpha: 0.5);
            Assert.AreEqual(0, rt.UpdateDisplay());

            var d = rt.CurrentDisplay();
            Assert.AreEqual(-1, d.WinnerClassId, "an idle display has no winner");
            Assert.AreEqual(GLMH14101Provenance.Idle, d.StateProvenance,
                "an idle display never claims intent provenance");
            Assert.IsNull(d.DecoderVersion);
        }

        [Test]
        public void ResetDisplay_RestoresIdle_IncludingCounters()
        {
            var src = new StubSource(
                new[] { P(1, 0.9f, 1.0), P(1, float.NaN, 2.0) },
                new[] { 1, 2 });
            var rt = new GLMH14101Runtime(src, smoothingAlpha: 1.0);
            rt.UpdateDisplay();
            rt.ResetDisplay();

            var d = rt.CurrentDisplay();
            Assert.AreEqual(-1, d.WinnerClassId);
            Assert.AreEqual(GLMH14101Provenance.Idle, d.StateProvenance);
            Assert.AreEqual(0, rt.RefusalCounts[(int)IntentRefusalCode.BadConfidence],
                "reset clears the refusal counters too");
            Assert.Throws<ArgumentException>(
                () => new GLMH14101Runtime(src, smoothingAlpha: 0.0),
                "alpha 0 is refused (no display update would ever happen)");
        }
    }
}
