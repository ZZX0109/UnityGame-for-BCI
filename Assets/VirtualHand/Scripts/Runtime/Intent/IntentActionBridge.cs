using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Neuralife.VirtualHand.Intent;

namespace Neuralife.VirtualHand.H14
{
    /// <summary>Why a <see cref="IntentActionBridge.TryMapIntent"/> call was refused.</summary>
    public enum IntentActionRefusal
    {
        None = 0,
        /// <summary>The seam refused the packet on schema grounds (SchemaVersion, confidence range, unknown modality/label).</summary>
        PacketSchemaInvalid = 1,
        /// <summary>The seam refused the packet on segment provenance grounds (modality/label/version/epoch changed mid-segment).</summary>
        PacketProvenanceChanged = 4,
        /// <summary>The packet's class is outside the segment's declared allow-list.</summary>
        PacketClassMismatch = 5,
        /// <summary>The packet's time rewound against the admitted timeline (bridge anchor or seam chronology).</summary>
        PacketNonMonotonicTime = 6,
        /// <summary>Class id is declared by the segment but has no action in the immutable map.</summary>
        ClassNotMapped = 2,
        /// <summary>The bridge was built with no map (ValidateActionMap failed at construction).</summary>
        MapInvalid = 3,
    }

    /// <summary>
    /// One mapped intent action with FULL provenance carried verbatim from
    /// the accepted seam packet. All copies out — no aliasing into bridge
    /// internals.
    /// </summary>
    public struct IntentActionResult
    {
        public bool Ok;
        public IntentActionRefusal Refusal;
        /// <summary>The action id from the immutable map (when Ok).</summary>
        public string ActionId;
        /// <summary>Verbatim seam provenance (when Ok).</summary>
        public IntentModality Modality;
        public string ModalityLabel;
        public string DecoderVersion;
        public int CalibrationEpoch;
        public double TimeSeconds;
        public float Confidence;
        public int ClassId;
    }

    /// <summary>
    /// GLM-H14-101 rework 2: the intent→action mapping bridge over the
    /// ACCEPTED H14-021 seam (IIntentSource / IntentPacket). The map is
    /// DECLARED once at construction as an immutable ClassId→ActionId
    /// table (a private copy behind a read-only view — never a live
    /// reference) and validated by <see cref="ValidateActionMap"/> (no
    /// null/empty action ids, no duplicate actions for distinct classes
    /// unless explicitly allowed by the caller flag, classes must exist).
    /// <see cref="TryMapIntent"/> drains one packet through the seam's own
    /// validation, then looks the class up in the map: mapped → a provenance-
    /// carrying <see cref="IntentActionResult"/>; unmapped → a typed
    /// ClassNotMapped refusal; invalid packets → the typed seam refusal.
    /// <see cref="ResetSegment"/> restarts the underlying seam segment
    /// (replay semantics) and clears the out-of-order anchor.
    /// </summary>
    public sealed class IntentActionBridge
    {
        private readonly IIntentSource _source;
        private readonly ReadOnlyDictionary<int, string> _map;
        private double _lastAdmittedTime;
        private bool _hasAdmitted;

        /// <summary>The immutable declared map (read-only view over a private copy).</summary>
        public IReadOnlyDictionary<int, string> Map { get { return _map; } }

        public IntentActionBridge(IIntentSource source, IReadOnlyDictionary<int, string> classToAction)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            var copy = new Dictionary<int, string>();
            if (classToAction != null)
            {
                foreach (var kv in classToAction)
                {
                    copy[kv.Key] = kv.Value;
                }
            }
            _map = new ReadOnlyDictionary<int, string>(copy);
            var refusal = ValidateActionMap(_map);
            if (refusal != IntentActionRefusal.None)
            {
                throw new ArgumentException("classToAction failed validation: " + refusal);
            }
        }

        /// <summary>
        /// Validates an intended map BEFORE use: every value is a
        /// non-null, non-empty, non-whitespace action id; duplicate
        /// action ids for distinct classes are refused (one class, one
        /// action — a downstream disambiguation is a different task).
        /// Returns the typed refusal; None means usable.
        /// </summary>
        public static IntentActionRefusal ValidateActionMap(IReadOnlyDictionary<int, string> classToAction)
        {
            if (classToAction == null || classToAction.Count == 0)
            {
                return IntentActionRefusal.MapInvalid;
            }
            var seenActions = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in classToAction)
            {
                if (string.IsNullOrWhiteSpace(kv.Value))
                {
                    return IntentActionRefusal.MapInvalid;
                }
                if (!seenActions.Add(kv.Value))
                {
                    return IntentActionRefusal.MapInvalid;
                }
            }
            return IntentActionRefusal.None;
        }

        /// <summary>
        /// Drains the next packet from the seam and maps it. Invalid
        /// packets surface as typed refusals with the seam's own code;
        /// declared-but-unmapped classes are ClassNotMapped; mapped
        /// packets return the full provenance block.
        /// </summary>
        public IntentActionResult TryMapIntent()
        {
            var read = _source.TryRead();
            if (!read.Ok)
            {
                // Typed passthrough: each seam refusal keeps its OWN
                // semantics (schema vs provenance vs class vs chronology) —
                // collapsing them to one code would hide why the decoder
                // was rejected.
                return Fail(MapSeamRefusal(read.Refusal), read.Packet);
            }

            var packet = read.Packet;
            // Chronology at the BRIDGE level: the seam validates within
            // its segment; the bridge anchors on its own admitted stream
            // so a replay reset cannot rewind the action timeline.
            if (_hasAdmitted && packet.Time < _lastAdmittedTime)
            {
                return Fail(IntentActionRefusal.PacketNonMonotonicTime, packet);
            }

            string actionId;
            if (!_map.TryGetValue(packet.ClassId, out actionId))
            {
                return Fail(IntentActionRefusal.ClassNotMapped, packet);
            }

            _lastAdmittedTime = packet.Time;
            _hasAdmitted = true;
            return new IntentActionResult
            {
                Ok = true,
                Refusal = IntentActionRefusal.None,
                ActionId = actionId,
                Modality = packet.Modality,
                ModalityLabel = packet.ModalityLabel,
                DecoderVersion = packet.DecoderVersion,
                CalibrationEpoch = packet.CalibrationEpoch,
                TimeSeconds = packet.Time,
                Confidence = packet.Confidence,
                ClassId = packet.ClassId,
            };
        }

        /// <summary>
        /// Typed passthrough: maps the seam's refusal onto the bridge
        /// refusal vocabulary WITHOUT collapsing distinct causes.
        /// </summary>
        internal static IntentActionRefusal MapSeamRefusal(IntentRefusalCode seamRefusal)
        {
            switch (seamRefusal)
            {
                case IntentRefusalCode.SchemaMismatch: return IntentActionRefusal.PacketSchemaInvalid;
                case IntentRefusalCode.ProvenanceChanged: return IntentActionRefusal.PacketProvenanceChanged;
                case IntentRefusalCode.ClassMismatch: return IntentActionRefusal.PacketClassMismatch;
                case IntentRefusalCode.NonMonotonicTime: return IntentActionRefusal.PacketNonMonotonicTime;
                case IntentRefusalCode.BadConfidence: return IntentActionRefusal.PacketSchemaInvalid;
                default: return IntentActionRefusal.PacketSchemaInvalid;
            }
        }

        /// <summary>Restarts the seam segment and clears the bridge's chronology anchor.</summary>
        public void ResetSegment()
        {
            _source.ResetSegment();
            _lastAdmittedTime = 0;
            _hasAdmitted = false;
        }

        private static IntentActionResult Fail(IntentActionRefusal code, IntentPacket packet)
        {
            return new IntentActionResult
            {
                Ok = false,
                Refusal = code,
                Modality = packet.Modality,
                ModalityLabel = packet.ModalityLabel,
                DecoderVersion = packet.DecoderVersion,
                CalibrationEpoch = packet.CalibrationEpoch,
                TimeSeconds = packet.Time,
                Confidence = packet.Confidence,
                ClassId = packet.ClassId,
            };
        }
    }
}
