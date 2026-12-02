using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Intent
{
    /// <summary>Modality of an intent packet. Labels preserved verbatim from DS-H14-021.</summary>
    public enum IntentModality
    {
        /// <summary>Motor imagery (EEG).</summary>
        MI = 0,
        /// <summary>Motor execution (EEG/EMG).</summary>
        ME = 1,
        /// <summary>Movement attempt (EMG/behavioural).</summary>
        MA = 2,
        /// <summary>Action observation (EEG; observation-primed imagery protocols).</summary>
        AO = 3,
    }

    /// <summary>Typed refusal for invalid intent packets.</summary>
    public enum IntentRefusalCode
    {
        None = 0,
        /// <summary>Confidence is NaN or outside 0..1.</summary>
        BadConfidence = 1,
        /// <summary>Class id does not match the segment's declared class set.</summary>
        ClassMismatch = 2,
        /// <summary>Sample time is not monotonic against the segment (late/rewound packet).</summary>
        NonMonotonicTime = 3,
        /// <summary>Modality, modality label, decoder version or calibration epoch changed mid-segment.</summary>
        ProvenanceChanged = 4,
        /// <summary>Packet fails schema/version validation.</summary>
        SchemaMismatch = 5,
    }

    /// <summary>
    /// One typed intent packet at the seam between a decoder and the shared
    /// control stack. Provenance fields (modality, task, decoder version,
    /// calibration epoch) travel with every sample so downstream consumers
    /// never confuse intent with joint measurement or assistance.
    /// Coordinates: latent/control space declared by the segment; unitless
    /// class probabilities; time is monotonic seconds on the segment clock.
    /// </summary>
    public struct IntentPacket
    {
        /// <summary>Schema version of this packet layout.</summary>
        public const int SchemaVersion = 1;

        /// <summary>r5: frozen signal-class label vocabulary (documented contract).</summary>
        public const string SignalLabelEeg = "EEG";
        public const string SignalLabelEmg = "EMG";
        public const string SignalLabelEegEmg = "EEG+EMG";

        public int Schema;
        public IntentModality Modality;
        public string ModalityLabel;   // "EEG" | "EMG" | "EEG+EMG"
        public int ClassId;
        public float Confidence;       // 0..1
        public double Time;            // monotonic seconds
        public string DecoderVersion;
        public int CalibrationEpoch;

        /// <summary>Structural validation independent of any segment state.</summary>
        public IntentRefusalCode ValidateSchema()
        {
            if (Schema != SchemaVersion) return IntentRefusalCode.SchemaMismatch;
            if (float.IsNaN(Confidence) || float.IsInfinity(Confidence) ||
                Confidence < 0f || Confidence > 1f) return IntentRefusalCode.BadConfidence;
            if (double.IsNaN(Time) || double.IsInfinity(Time)) return IntentRefusalCode.NonMonotonicTime;
            if (string.IsNullOrEmpty(DecoderVersion)) return IntentRefusalCode.ProvenanceChanged;
            // r5 review: the modality ENUM DOMAIN is part of the schema — a
            // cast-through (IntentModality)99 is not a known intent modality
            // and must be refused even when every other field is valid and
            // the class id is known. Enum.IsDefined rejects undefined casts
            // but accepts the four legal values MI/ME/MA/AO.
            if (!Enum.IsDefined(typeof(IntentModality), Modality)) return IntentRefusalCode.SchemaMismatch;
            // The modality LABEL vocabulary is frozen by the seam contract:
            // only the documented signal classes are schema-valid. Empty and
            // unknown labels (e.g. "fMRI") are schema mismatches, not
            // provenance changes — the segment-level binding still applies
            // in Validate.
            if (ModalityLabel != SignalLabelEeg && ModalityLabel != SignalLabelEmg && ModalityLabel != SignalLabelEegEmg)
                return IntentRefusalCode.SchemaMismatch;
            return IntentRefusalCode.None;
        }
    }

    /// <summary>Outcome of reading one intent sample.</summary>
    public struct IntentReadResult
    {
        public bool Ok;
        public IntentPacket Packet;
        public IntentRefusalCode Refusal;
    }

    /// <summary>
    /// Provider-neutral intent source seam. Decoders adapt to this interface;
    /// the shared control stack consumes it. Low-dimensional intent only —
    /// never joint measurements, never assistance commands.
    /// </summary>
    public interface IIntentSource
    {
        /// <summary>Declared segment class ids (sorted, immutable view).</summary>
        IReadOnlyList<int> DeclaredClasses { get; }

        /// <summary>Modality label of the segment ("EEG" | "EMG" | "EEG+EMG").</summary>
        string ModalityLabel { get; }

        /// <summary>Decoder version bound at segment start.</summary>
        string DecoderVersion { get; }

        /// <summary>Calibration epoch bound at segment start.</summary>
        int CalibrationEpoch { get; }

        /// <summary>Attempts to read the next intent sample.</summary>
        IntentReadResult TryRead();

        /// <summary>Restarts the segment from its beginning (replay semantics).</summary>
        void ResetSegment();

        /// <summary>Validates a packet against the bound segment provenance.</summary>
        IntentRefusalCode Validate(in IntentPacket packet);
    }

    /// <summary>
    /// Deterministic replay adapter over an offline fixture of intent packets.
    /// Immutable: the fixture is never modified; ResetSegment restarts the
    /// cursor. Replay is byte-for-byte deterministic across resets.
    ///
    /// Rework r2: the class ALLOW-LIST is frozen from independent scenario
    /// metadata (a constructor parameter) — a misspelled/unknown class inside
    /// the fixture can never become "known" by being replayed. The declared
    /// view is genuinely immutable (ReadOnlyCollection over a private copy).
    /// </summary>
    public sealed class IntentReplaySource : IIntentSource
    {
        private readonly IntentPacket[] _packets;
        private readonly System.Collections.ObjectModel.ReadOnlyCollection<int> _classes;
        private readonly HashSet<int> _classSet;
        private int _cursor;
        // Rework r3: the chronology anchor is the last ADMITTED packet, not
        // the previous raw fixture entry — a refused future-dated packet
        // must never suppress a valid following packet.
        private double _lastAdmittedTime;
        private bool _hasAdmitted;

        private readonly IntentModality _declaredModality;

        public IntentReplaySource(IReadOnlyList<IntentPacket> fixture, IntentModality modality,
            IReadOnlyList<int> declaredClasses)
        {
            if (fixture == null || fixture.Count == 0)
                throw new ArgumentException("fixture must contain at least one packet");
            if (declaredClasses == null || declaredClasses.Count == 0)
                throw new ArgumentException("the class allow-list must come from independent scenario metadata");
            _declaredModality = modality;

            _packets = new IntentPacket[fixture.Count];
            for (int i = 0; i < fixture.Count; i++)
            {
                // r4 review: the fixture's ORIGINAL modality is preserved —
                // overwriting it here masked a modality mismatch between the
                // fixture and the declared segment modality. Validate now
                // sees the raw value and refuses genuine mismatches.
                _packets[i] = fixture[i];
            }

            // Independent allow-list: private sorted copy + a true read-only view.
            var sorted = new List<int>(declaredClasses);
            sorted.Sort();
            _classes = new System.Collections.ObjectModel.ReadOnlyCollection<int>(sorted);
            _classSet = new HashSet<int>(sorted);
        }

        public IReadOnlyList<int> DeclaredClasses => _classes;
        // Rework r2: _classes is a ReadOnlyCollection wrapping a private list
        // — a cast-back to List<T> fails, the allow-list cannot be mutated.
        public string ModalityLabel => _packets[0].ModalityLabel;
        public string DecoderVersion => _packets[0].DecoderVersion;
        public int CalibrationEpoch => _packets[0].CalibrationEpoch;

        public IntentReadResult TryRead()
        {
            if (_cursor >= _packets.Length)
                return new IntentReadResult { Ok = false, Refusal = IntentRefusalCode.NonMonotonicTime };

            var packet = _packets[_cursor];
            var refusal = Validate(packet);
            if (refusal != IntentRefusalCode.None)
            {
                _cursor++; // skip the invalid packet; the caller sees the refusal
                return new IntentReadResult { Ok = false, Packet = packet, Refusal = refusal };
            }
            _cursor++;
            CommitAdmittedTime(packet.Time); // anchor advances ONLY on successful reads
            return new IntentReadResult { Ok = true, Packet = packet, Refusal = IntentRefusalCode.None };
        }

        public void ResetSegment()
        {
            _cursor = 0;
            _hasAdmitted = false;
            _lastAdmittedTime = 0;
        }

        public IntentRefusalCode Validate(in IntentPacket packet)
        {
            var schema = packet.ValidateSchema();
            if (schema != IntentRefusalCode.None) return schema;

            // Rework r3: FULL segment provenance binding — modality enum,
            // modality label, decoder version and calibration epoch must all
            // match the segment. An EEG→EMG or MI→AO change with unchanged
            // version/epoch is a provenance break, never silently accepted.
            // r4 review: modality is checked against the DECLARED segment
            // modality (the fixture's raw value is preserved, never
            // overwritten); label/version/epoch bind to the segment head.
            var head = _packets[0];
            if (packet.Modality != _declaredModality ||
                !string.Equals(packet.ModalityLabel, head.ModalityLabel, StringComparison.Ordinal) ||
                !string.Equals(packet.DecoderVersion, head.DecoderVersion, StringComparison.Ordinal) ||
                packet.CalibrationEpoch != head.CalibrationEpoch)
                return IntentRefusalCode.ProvenanceChanged;

            // Implicit class mapping is forbidden: classes outside the
            // INDEPENDENT allow-list are refused (a fixture class id that is
            // not in the metadata is simply a mismatch).
            if (!_classSet.Contains(packet.ClassId)) return IntentRefusalCode.ClassMismatch;

            // r4 review: Validate is PURE — chronology is judged against
            // the last ADMITTED packet but this method does NOT mutate the
            // anchor. TryRead advances the anchor only after a successful
            // read, so a validation-only call can never poison subsequent
            // valid replay.
            if (_hasAdmitted && packet.Time < _lastAdmittedTime)
                return IntentRefusalCode.NonMonotonicTime;
            return IntentRefusalCode.None;
        }

        /// <summary>r4: anchor advance lives with the successful read, not the validation.</summary>
        void CommitAdmittedTime(double packetTime)
        {
            _lastAdmittedTime = packetTime;
            _hasAdmitted = true;
        }
    }
}
