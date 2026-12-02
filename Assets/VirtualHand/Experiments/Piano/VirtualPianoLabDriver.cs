using System;
using System.Collections.Generic;
using System.Globalization;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Experiments.Piano
{
    /// <summary>
    /// GLM-H12-105: deterministic VirtualPianoLab driver. Maps unique key
    /// object ids to note names, replays fixed FingerContactEvent fixtures
    /// through a <see cref="PianoContactPlayer"/>, and exports the
    /// NoteOn/NoteOff/Cancelled trace with hand+finger identity, source,
    /// clock and per-onset relative timing as recomputable JSON lines.
    /// Software-only: visual key feedback and local synthesized audio are
    /// scene concerns and stay independent of contact authorization.
    /// </summary>
    public sealed class VirtualPianoLabDriver
    {
        /// <summary>Deterministic default key layout: 14 keys, C4..B4 left hand row, C5..B5 right hand row.</summary>
        public static Dictionary<int, string> DefaultKeyMap()
        {
            var map = new Dictionary<int, string>();
            string[] left = { "C4", "D4", "E4", "F4", "G4", "A4", "B4" };
            string[] right = { "C5", "D5", "E5", "F5", "G5", "A5", "B5" };
            for (int i = 0; i < left.Length; i++) map[100 + i] = left[i];   // left-hand row keys
            for (int i = 0; i < right.Length; i++) map[200 + i] = right[i]; // right-hand row keys
            return map;
        }

        public const string RunId = "GLM-H12-105-virtualpianolab-r19";

        readonly PianoContactPlayer _player;
        readonly Dictionary<int, string> _keyMap;
        ulong _syntheticSequence;

        public VirtualPianoLabDriver(Dictionary<int, string> keyMap = null)
        {
            _keyMap = keyMap ?? DefaultKeyMap();
            _player = new PianoContactPlayer(_keyMap);
        }

        public PianoContactPlayer Player => _player;
        public IReadOnlyDictionary<int, string> KeyMap => _keyMap;

        /// <summary>Feeds one authorized event batch in order.</summary>
        public void ConsumeAuthorizedEvents(IReadOnlyList<FingerContactEvent> events)
        {
            _player.ConsumeAuthorizedEvents(events);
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
            sb.Append("{\"run_id\":\"").Append(RunId).Append("\",\"clock\":\"seconds\"");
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
                sb.Append(",\"t\":").Append(e.TimeSeconds.ToString("R", CultureInfo.InvariantCulture));
                sb.Append(",\"delta_prev_onset\":")
                  .Append(e.DeltaFromPreviousOnset.ToString("R", CultureInfo.InvariantCulture));
                sb.Append("}");
            }
            sb.Append("\n],\"summary\":\"").Append(_player.SummaryLine()).Append("\"}");
            return sb.ToString();
        }

        /// <summary>Per-chord relative timing: for each onset, seconds since the previous onset.</summary>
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
