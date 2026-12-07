using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    /// <summary>
    /// Scene-facing VirtualPianoLab ledger. Maps unique spatial key object
    /// ids to note names, consumes the scene's already-drained public Host
    /// event batch through a <see cref="PianoContactPlayer"/>, and exports the
    /// NoteOn/NoteOff/Cancelled trace with hand+finger identity, source,
    /// clock and per-onset relative timing as recomputable JSON lines.
    /// Software-only: visual key feedback and local synthesized audio are
    /// scene concerns and stay independent of contact authorization.
    /// </summary>
    public sealed class VirtualPianoLabDriver
    {
        /// <summary>Default 24-semitone layout, C4 through B5.</summary>
        public static Dictionary<int, string> DefaultKeyMap() => DefaultKeyMap(24, 60);

        /// <summary>
        /// Creates a contiguous semitone layout with stable object IDs. The
        /// scene builder uses this to author piano ranges without changing
        /// the event consumer or contact routing.
        /// </summary>
        public static Dictionary<int, string> DefaultKeyMap(int keyCount, int firstMidiNote)
        {
            if (keyCount < 1 || keyCount > 88)
                throw new ArgumentOutOfRangeException(nameof(keyCount), keyCount,
                    "A piano layout must contain between 1 and 88 semitone keys.");
            if (firstMidiNote < 0 || firstMidiNote + keyCount > 128)
                throw new ArgumentOutOfRangeException(nameof(firstMidiNote), firstMidiNote,
                    "The configured piano notes must stay within MIDI note numbers 0 through 127.");

            var map = new Dictionary<int, string>();
            for (int i = 0; i < keyCount; i++)
                map[2000 + i] = NoteNameFromMidi(firstMidiNote + i);
            return map;
        }

        public static string NoteNameFromMidi(int midiNote)
        {
            if (midiNote < 0 || midiNote > 127)
                throw new ArgumentOutOfRangeException(nameof(midiNote), midiNote,
                    "MIDI note numbers must be within 0 through 127.");
            string[] pitchNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
            return pitchNames[midiNote % 12] + (midiNote / 12 - 1).ToString(CultureInfo.InvariantCulture);
        }

        public const string RunId = "CODEX-H12-005-dexterous-input-lab";

        readonly PianoContactPlayer _player;
        readonly Dictionary<int, string> _keyMap;
        ulong _syntheticSequence;

        public VirtualPianoLabDriver(Dictionary<int, string> keyMap = null,
            bool acceptsInferredContacts = false)
        {
            _keyMap = keyMap != null
                ? new Dictionary<int, string>(keyMap)
                : DefaultKeyMap();
            _player = new PianoContactPlayer(_keyMap, acceptsInferredContacts);
        }

        public PianoContactPlayer Player => _player;
        public IReadOnlyDictionary<int, string> KeyMap => _keyMap;

        /// <summary>Feeds one authorized event batch in order.</summary>
        public void ConsumeAuthorizedEvents(IReadOnlyList<FingerContactEvent> events)
        {
            _player.ConsumeAuthorizedEvents(events);
        }

        public void ConsumeAuthorizedEvents(IReadOnlyList<FingerContactEvent> events,
            IReadOnlyList<FingertipEventContext> contexts)
        {
            _player.ConsumeAuthorizedEvents(events, contexts);
        }

        /// <summary>
        /// Whole-hand tracking-loss release (single-hand Cancel semantics:
        /// only that hand's open episodes close).
        /// </summary>
        public void ReleaseHand(FingerContactHand hand, double time)
        {
            _syntheticSequence++;
            _player.ReleaseHand(hand, time, _syntheticSequence);
        }

        /// <summary>
        /// Exports the ledger as deterministic JSON lines: kind, note,
        /// object, hand side, finger, source, sequence, clock and the
        /// per-onset delta from the previous onset in seconds.
        /// </summary>
        public string ExportTrace()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"schema_version\":2,\"run_id\":\"").Append(RunId)
                .Append("\",\"clock\":\"seconds\"");
            sb.Append(",\"keys\":").Append(_keyMap.Count);
            sb.Append(",\"events\":[\n");
            var ledger = _player.Ledger;
            for (int i = 0; i < ledger.Count; i++)
            {
                var e = ledger[i];
                if (i > 0) sb.Append(",\n");
                sb.Append("{\"kind\":\"").Append(e.Kind).Append("\"");
                sb.Append(",\"note\":\"").Append(e.Note).Append("\"");
                sb.Append(",\"object_id\":").Append(e.ObjectId);
                sb.Append(",\"hand\":\"").Append(e.Hand).Append("\"");
                sb.Append(",\"finger\":\"").Append(e.Finger).Append("\"");
                sb.Append(",\"source\":\"").Append(e.TruthSource).Append("\"");
                sb.Append(",\"seq\":").Append(e.Sequence);
                sb.Append(",\"onset_seq\":").Append(e.OnsetSequence);
                sb.Append(",\"t\":").Append(e.TimeSeconds.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"duration_s\":").Append(e.DurationSeconds.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"delta_prev_onset\":")
                  .Append(e.DeltaFromPreviousOnset.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"has_previous_same_note_onset\":")
                  .Append(e.HasPreviousSameNoteOnset ? "true" : "false");
                sb.Append(",\"repeat_interval_s\":")
                  .Append(e.RepeatIntervalSeconds.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"overlaps_held_note\":")
                  .Append(e.OverlapsHeldNote ? "true" : "false");
                sb.Append(",\"offset_from_earliest_held_onset_s\":")
                  .Append(e.OffsetFromEarliestHeldOnsetSeconds.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"has_frame_context\":").Append(e.HasFrameContext ? "true" : "false");
                sb.Append(",\"epoch\":").Append(e.HasFrameContext ? e.Epoch.ToString(CultureInfo.InvariantCulture) : "null");
                sb.Append(",\"revision\":").Append(e.HasFrameContext ? e.Revision.ToString(CultureInfo.InvariantCulture) : "null");
                sb.Append(",\"input_source\":\"").Append(JsonEscape(e.InputSource)).Append("\"");
                sb.Append(",\"pose_source\":\"").Append(JsonEscape(e.PoseControlSource)).Append("\"");
                sb.Append(",\"measured\":").Append(e.IsMeasured ? "true" : "false");
                sb.Append(",\"assistance_active\":").Append(e.AssistanceActive ? "true" : "false");
                sb.Append("}");
            }
            sb.Append("\n],\"raw_input_sequence\":[");
            var rawInput = _player.RawInput;
            for (int i = 0; i < rawInput.Count; i++)
            {
                PianoContactPlayer.RawInputEvent e = rawInput[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"decision\":\"").Append(JsonEscape(e.Decision)).Append("\"")
                  .Append(",\"applied\":").Append(e.Applied ? "true" : "false")
                  .Append(",\"event_valid\":").Append(e.EventValid ? "true" : "false")
                  .Append(",\"refusal\":\"").Append(JsonEscape(e.RefusalReason)).Append("\"")
                  .Append(",\"type\":\"").Append(e.Type).Append("\"")
                  .Append(",\"episode_id\":").Append(e.EpisodeId)
                  .Append(",\"seq\":").Append(e.Sequence)
                  .Append(",\"t\":").Append(NumberOrNull(e.TimeSeconds))
                  .Append(",\"hand\":\"").Append(e.Hand).Append("\"")
                  .Append(",\"finger\":\"").Append(e.Finger).Append("\"")
                  .Append(",\"object_id\":").Append(e.ObjectId)
                  .Append(",\"point\":");
                AppendVector(sb, e.Point);
                sb.Append(",\"normal\":");
                AppendVector(sb, e.Normal);
                sb.Append(",\"truth_source\":\"").Append(e.TruthSource).Append("\"")
                  .Append(",\"cancel_reason\":\"").Append(e.CancelReason).Append("\"")
                  .Append(",\"has_frame_context\":").Append(e.HasFrameContext ? "true" : "false")
                  .Append(",\"frame_t\":").Append(e.HasFrameContext ? NumberOrNull(e.FrameTimestamp) : "null")
                  .Append(",\"epoch\":").Append(e.HasFrameContext ? e.Epoch.ToString(CultureInfo.InvariantCulture) : "null")
                  .Append(",\"revision\":").Append(e.HasFrameContext ? e.Revision.ToString(CultureInfo.InvariantCulture) : "null")
                  .Append(",\"input_source\":\"").Append(JsonEscape(e.InputSource)).Append("\"")
                  .Append(",\"pose_source\":\"").Append(JsonEscape(e.PoseControlSource)).Append("\"")
                  .Append(",\"measured\":").Append(e.IsMeasured ? "true" : "false")
                  .Append(",\"assistance_active\":").Append(e.AssistanceActive ? "true" : "false")
                  .Append(",\"source_changed\":").Append(e.SourceChanged ? "true" : "false")
                  .Append('}');
            }
            sb.Append("],\"refusals\":[");
            var refusals = _player.Refusals;
            for (int i = 0; i < refusals.Count; i++)
            {
                var r = refusals[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"reason\":\"").Append(JsonEscape(r.Reason)).Append("\"")
                  .Append(",\"type\":\"").Append(r.InputType).Append("\"")
                  .Append(",\"seq\":").Append(r.Sequence)
                  .Append(",\"t\":").Append(NumberOrNull(r.TimeSeconds))
                  .Append(",\"hand\":\"").Append(r.Hand).Append("\"")
                  .Append(",\"finger\":\"").Append(r.Finger).Append("\"")
                  .Append(",\"object_id\":").Append(r.ObjectId)
                  .Append(",\"truth_source\":\"").Append(r.TruthSource).Append("\"}");
            }
            sb.Append("],\"summary\":\"").Append(JsonEscape(_player.SummaryLine())).Append("\"}");
            return sb.ToString();
        }

        internal static string JsonEscape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var escaped = new StringBuilder(value.Length + 8);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '\\': escaped.Append("\\\\"); break;
                    case '"': escaped.Append("\\\""); break;
                    case '\b': escaped.Append("\\b"); break;
                    case '\f': escaped.Append("\\f"); break;
                    case '\n': escaped.Append("\\n"); break;
                    case '\r': escaped.Append("\\r"); break;
                    case '\t': escaped.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            escaped.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            escaped.Append(c);
                        break;
                }
            }
            return escaped.ToString();
        }

        internal static string NumberOrNull(double value) => double.IsNaN(value) || double.IsInfinity(value)
            ? "null" : value.ToString("R", CultureInfo.InvariantCulture);

        static void AppendVector(StringBuilder sb, UnityEngine.Vector3 value)
        {
            sb.Append('[').Append(NumberOrNull(value.x)).Append(',')
                .Append(NumberOrNull(value.y)).Append(',')
                .Append(NumberOrNull(value.z)).Append(']');
        }

        /// <summary>Global inter-onset spacing; overlap offsets are exported per onset for chord timing.</summary>
        public List<double> OnsetDeltas()
        {
            var deltas = new List<double>();
            foreach (var e in _player.Ledger)
                if (e.Kind == PianoContactPlayer.TerminalKind.NoteOn)
                    deltas.Add(e.DeltaFromPreviousOnset);
            return deltas;
        }
    }
}
