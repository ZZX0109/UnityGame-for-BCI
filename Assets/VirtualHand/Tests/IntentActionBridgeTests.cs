using System.Collections.Generic;
using NUnit.Framework;
using Neuralife.VirtualHand.H14;
using Neuralife.VirtualHand.Intent;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H14-101 rework 2: the IntentActionBridge over the accepted
    /// seam. Spec-mandated coverage: all four modalities (MI/ME/MA/AO),
    /// unknown-class refusal, out-of-order refusal, reset semantics, an
    /// immutable declared map, ValidateActionMap, and a provenance-carrying
    /// result. Strengths snapshot immunity is asserted on the display.
    /// </summary>
    public class IntentActionBridgeTests
    {
        private static IntentPacket Packet(int classId, double time, string label = "EEG",
            IntentModality modality = IntentModality.MI, float confidence = 0.9f,
            string decoder = "ds-h14-021/1.0", int epoch = 3)
        {
            return new IntentPacket
            {
                Schema = IntentPacket.SchemaVersion,
                Modality = modality,
                ModalityLabel = label,
                ClassId = classId,
                Confidence = confidence,
                Time = time,
                DecoderVersion = decoder,
                CalibrationEpoch = epoch,
            };
        }

        private static IntentReplaySource Source(IntentPacket[] packets, IntentModality modality)
        {
            return new IntentReplaySource(packets, modality, new[] { 0, 1, 2, 3 });
        }

        private static IReadOnlyDictionary<int, string> Map()
        {
            return new Dictionary<int, string>
            {
                { 0, "grasp/close" },
                { 1, "grasp/open" },
                { 2, "wrist/flex" },
                { 3, "wrist/extend" },
            };
        }

        [Test]
        public void Map_CoversAllFourModalities_WithFullProvenance()
        {
            var fixtures = new[]
            {
                new { Modality = IntentModality.MI, Label = "EEG" },
                new { Modality = IntentModality.ME, Label = "EMG" },
                new { Modality = IntentModality.MA, Label = "EMG" },
                new { Modality = IntentModality.AO, Label = "EEG" },
            };
            foreach (var fx in fixtures)
            {
                var src = Source(new[]
                {
                    Packet(0, 1.0, fx.Label, fx.Modality),
                }, fx.Modality);
                var bridge = new IntentActionBridge(src, Map());

                var result = bridge.TryMapIntent();
                Assert.IsTrue(result.Ok, fx.Modality + " must map");
                Assert.AreEqual("grasp/close", result.ActionId);
                Assert.AreEqual(fx.Modality, result.Modality, "provenance: modality verbatim");
                Assert.AreEqual(fx.Label, result.ModalityLabel);
                Assert.AreEqual("ds-h14-021/1.0", result.DecoderVersion);
                Assert.AreEqual(3, result.CalibrationEpoch);
                Assert.AreEqual(1.0, result.TimeSeconds, 1e-9);
                Assert.AreEqual(0.9f, result.Confidence, 1e-5f);
                Assert.AreEqual(0, result.ClassId);
            }
        }

        [Test]
        public void UnknownButDeclaredClassWithoutMapping_IsClassNotMapped()
        {
            // Class 2 is declared by the seam allow-list but the bridge map
            // covers only 0/1: a DECLARED-but-unmapped class is a typed
            // ClassNotMapped (distinct from the seam's ClassMismatch).
            var src = Source(new[]
            {
                Packet(0, 1.0),
                Packet(2, 2.0),
            }, IntentModality.MI);
            var bridge = new IntentActionBridge(src, new Dictionary<int, string>
            {
                { 0, "grasp/close" },
                { 1, "grasp/open" },
            });

            Assert.IsTrue(bridge.TryMapIntent().Ok);
            var r = bridge.TryMapIntent();
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(IntentActionRefusal.ClassNotMapped, r.Refusal);
        }

        [Test]
        public void OutOfOrderPacket_AfterAdmission_IsRefused_ResetRestores()
        {
            var src = Source(new[]
            {
                Packet(0, 5.0),
                Packet(1, 4.0), // rewound against the admitted anchor
                Packet(1, 6.0), // valid continuation
            }, IntentModality.MI);
            var bridge = new IntentActionBridge(src, Map());

            Assert.IsTrue(bridge.TryMapIntent().Ok);
            var late = bridge.TryMapIntent();
            Assert.IsFalse(late.Ok, "a rewound packet cannot drive actions");
            Assert.AreEqual(IntentActionRefusal.PacketNonMonotonicTime, late.Refusal);

            Assert.IsTrue(bridge.TryMapIntent().Ok, "a valid following packet still maps");

            // Reset: the segment restarts and the bridge anchor clears.
            bridge.ResetSegment();
            var replay = bridge.TryMapIntent();
            Assert.IsTrue(replay.Ok, "after reset the replay re-maps from the beginning");
            Assert.AreEqual(0, replay.ClassId);
        }

        [Test]
        public void ValidateActionMap_RejectsNullEmptyAndDuplicateActions()
        {
            Assert.AreEqual(IntentActionRefusal.MapInvalid, IntentActionBridge.ValidateActionMap(null));
            Assert.AreEqual(IntentActionRefusal.MapInvalid,
                IntentActionBridge.ValidateActionMap(new Dictionary<int, string>()));
            Assert.AreEqual(IntentActionRefusal.MapInvalid,
                IntentActionBridge.ValidateActionMap(new Dictionary<int, string> { { 0, " " } }));
            Assert.AreEqual(IntentActionRefusal.MapInvalid,
                IntentActionBridge.ValidateActionMap(new Dictionary<int, string> { { 0, null } }));
            Assert.AreEqual(IntentActionRefusal.MapInvalid,
                IntentActionBridge.ValidateActionMap(new Dictionary<int, string>
                {
                    { 0, "same" },
                    { 1, "same" },
                }), "distinct classes may not share one action id");
            Assert.AreEqual(IntentActionRefusal.None,
                IntentActionBridge.ValidateActionMap(Map()));
        }

        [Test]
        public void Constructor_RejectsAnInvalidMap_AndTheMapIsImmutable()
        {
            Assert.Throws<System.ArgumentException>(() =>
                new IntentActionBridge(Source(new[] { Packet(0, 1.0) }, IntentModality.MI),
                    new Dictionary<int, string>()));

            var bridge = new IntentActionBridge(Source(new[] { Packet(0, 1.0) }, IntentModality.MI), Map());
            Assert.Throws<System.NotSupportedException>(() =>
            {
                var dict = (System.Collections.Generic.IDictionary<int, string>)bridge.Map;
                dict[9] = "hijacked";
            }, "the declared map view cannot be mutated");
        }

        [Test]
        public void InvalidPacket_IsAPacketInvalidRefusal_WithSeamCode()
        {
            var src = Source(new[]
            {
                Packet(0, 1.0),
                Packet(1, 2.0, confidence: float.NaN),
            }, IntentModality.MI);
            var bridge = new IntentActionBridge(src, Map());

            Assert.IsTrue(bridge.TryMapIntent().Ok);
            var bad = bridge.TryMapIntent();
            Assert.IsFalse(bad.Ok);
            Assert.AreEqual(IntentActionRefusal.PacketSchemaInvalid, bad.Refusal);
        }

        [Test]
        public void Rework3_SeamRefusals_PassthroughTyped()
        {
            // Schema refusal (NaN confidence) -> PacketSchemaInvalid.
            var src = Source(new[]
            {
                Packet(0, 1.0),
                Packet(1, 2.0, confidence: float.NaN),
            }, IntentModality.MI);
            var bridge = new IntentActionBridge(src, Map());
            Assert.IsTrue(bridge.TryMapIntent().Ok);
            var schemaRefused = bridge.TryMapIntent();
            Assert.IsFalse(schemaRefused.Ok);
            Assert.AreEqual(IntentActionRefusal.PacketSchemaInvalid, schemaRefused.Refusal);

            // Provenance refusal (decoder version change mid-segment) ->
            // PacketProvenanceChanged, NOT a collapsed PacketInvalid.
            var src2 = Source(new[]
            {
                Packet(0, 10.0, decoder: "ds/1.0"),
                Packet(1, 11.0, decoder: "ds/2.0"), // version drift inside one segment
            }, IntentModality.MI);
            var bridge2 = new IntentActionBridge(src2, Map());
            Assert.IsTrue(bridge2.TryMapIntent().Ok);
            var driftedRefused = bridge2.TryMapIntent();
            Assert.IsFalse(driftedRefused.Ok);
            Assert.AreEqual(IntentActionRefusal.PacketProvenanceChanged, driftedRefused.Refusal);
        }

        [Test]
        public void Rework3_ClassMismatch_PassthroughTyped()
        {
            // A class outside the segment allow-list is a seam
            // ClassMismatch -> PacketClassMismatch (distinct from
            // declared-but-unmapped ClassNotMapped).
            var src = Source(new[]
            {
                Packet(7, 1.0),
            }, IntentModality.MI);
            var bridge = new IntentActionBridge(src, Map());
            var r = bridge.TryMapIntent();
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(IntentActionRefusal.PacketClassMismatch, r.Refusal);
        }

        [Test]
        public void DisplayStrengths_SnapshotIsImmutable()
        {
            // Public pipeline: replay source -> runtime UpdateDisplay ->
            // CurrentDisplay snapshot; the cast-back tamper must not touch
            // the internal state (codex-review-20261204 defect).
            var packets = new[]
            {
                Packet(0, 1.0),
                Packet(1, 2.0),
            };
            var src = Source(packets, IntentModality.MI);
            var runtime = new GLMH14101Runtime(src, smoothingAlpha: 0.5);
            runtime.UpdateDisplay();
            var display = runtime.CurrentDisplay();

            double tamperedExpected = display.Strengths[0];
            ((double[])display.Strengths)[0] = 99.0; // cast-back tamper
            Assert.AreEqual(tamperedExpected, display.Strengths[0], 1e-9,
                "the tampered alias is not the snapshot state (getter clones)");

            var second = runtime.CurrentDisplay();
            Assert.AreNotEqual(99.0, second.Strengths[0],
                "a FRESH snapshot is unaffected by the earlier cast-back tamper");
            Assert.AreEqual(tamperedExpected, second.Strengths[0], 1e-9,
                "the internal EMA state was never touched by the tamper");
        }
    }
}
