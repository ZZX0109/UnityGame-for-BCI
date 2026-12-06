using System;
using System.Collections.Generic;
using System.Globalization;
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
        public static Dictionary<int, string> DefaultKeyMap()
        {
            var map = new Dictionary<int, string>();
            string[] pitchNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
            for (int i = 0; i < 24; i++)
                map[2000 + i] = pitchNames[i % 12] + (4 + i / 12).ToString(CultureInfo.InvariantCulture);
            return map;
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
            sb.Append("\n],\"refusals\":[");
            var refusals = _player.Refusals;
            for (int i = 0; i < refusals.Count; i++)
            {
                var r = refusals[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"reason\":\"").Append(JsonEscape(r.Reason)).Append("\"")
                  .Append(",\"type\":\"").Append(r.InputType).Append("\"")
                  .Append(",\"seq\":").Append(r.Sequence)
                  .Append(",\"t\":").Append(r.TimeSeconds.ToString("R", CultureInfo.InvariantCulture))
                  .Append(",\"hand\":\"").Append(r.Hand).Append("\"")
                  .Append(",\"finger\":\"").Append(r.Finger).Append("\"")
                  .Append(",\"object_id\":").Append(r.ObjectId)
                  .Append(",\"truth_source\":\"").Append(r.TruthSource).Append("\"}");
            }
            sb.Append("],\"summary\":\"").Append(JsonEscape(_player.SummaryLine())).Append("\"}");
            return sb.ToString();
        }

        static string JsonEscape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("\r", "\\r").Replace("\n", "\\n");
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
