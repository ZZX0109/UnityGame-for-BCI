using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Experiments.Piano
{
    /// <summary>
    /// GLM-H12-105: piano-key contact episode ledger. Consumes already-
    /// authorized FingerContactEvent batches (Down/Held/Up/Cancel) and turns
    /// each per-(hand,finger) episode into a NoteOn/NoteOff/Cancelled record.
    /// Sustained Held never re-attacks; a re-press after lift is a second
    /// onset; a note keeps sounding while any other finger still holds it;
    /// a Cancel releases only the addressed hand's episode; predicted
    /// (InferredContact) or unauthorized input stays silent.
    /// </summary>
    public class PianoContactPlayer
    {
        public enum TerminalKind
        {
            NoteOn = 0,
            NoteOff = 1,
            Cancelled = 2,
        }

        /// <summary>One ledger line: an onset or the terminal that closes an episode.</summary>
        public sealed class NoteEvent
        {
            public TerminalKind Kind;
            public string Note;
            public int ObjectId;
            public FingerContactHand Hand;
            public FingerContactFinger Finger;
            public FingerContactTruthSource TruthSource;
            public ulong Sequence;
            public double TimeSeconds;
            /// <summary>Set at export: seconds since the previous NoteOn (0 for the first).</summary>
            public double DeltaFromPreviousOnset;
        }

        /// <summary>A silently refused input (duplicate, late, unknown key, unauthorized source).</summary>
        public sealed class Refusal
        {
            public string Reason;
            public FingerContactEventType InputType;
            public ulong Sequence;
            public double TimeSeconds;
        }

        struct Episode
        {
            public int ObjectId;
            public string Note;
        }

        readonly Dictionary<int, string> _noteByKeyObjectId;
        readonly Dictionary<long, Episode> _openEpisodes = new Dictionary<long, Episode>();
        readonly Dictionary<string, int> _activeHolderCounts = new Dictionary<string, int>();
        readonly List<NoteEvent> _ledger = new List<NoteEvent>();
        readonly List<Refusal> _refusals = new List<Refusal>();
        readonly bool _acceptsInferred;

        // r8 (hb-20261203 review): per-channel monotonic watermarks - after
        // Up, a REPLAYED older Down must NOT create a false new onset.
        readonly Dictionary<long, ulong> _channelSequence = new Dictionary<long, ulong>();
        readonly Dictionary<long, double> _channelTime = new Dictionary<long, double>();

        double _lastOnsetTime;
        // r8 (hb-20261203 review): per-channel monotonic watermarks -
        // after Up, a REPLAYED older Down must NOT create a false onset.
        bool _hasLastOnset;

        public PianoContactPlayer(Dictionary<int, string> noteByKeyObjectId, bool acceptsInferred = false)
        {
            _noteByKeyObjectId = noteByKeyObjectId != null
                ? new Dictionary<int, string>(noteByKeyObjectId)
                : new Dictionary<int, string>();
            _acceptsInferred = acceptsInferred;
        }

        public IReadOnlyList<NoteEvent> Ledger => _ledger;
        public IReadOnlyList<Refusal> Refusals => _refusals;
        public int OnsetCount { get; private set; }
        public int TerminalCount { get; private set; }

        public bool IsNoteActive(string note) =>
            _activeHolderCounts.TryGetValue(note, out var n) && n > 0;

        static long EpisodeKey(FingerContactHand hand, FingerContactFinger finger) =>
            ((long)hand << 8) | (int)finger;

        /// <summary>
        /// Processes one authorized batch in order. Unknown keys, predicted
        /// sources, duplicate/late events are refused silently: no fake note.
        /// </summary>
        public void ConsumeAuthorizedEvents(IReadOnlyList<FingerContactEvent> events)
        {
            if (events == null) return;
            for (int i = 0; i < events.Count; i++)
                Consume(events[i]);
        }

        void Consume(in FingerContactEvent e)
        {
            // Provenance gate: inferred (predicted) contact is not an
            // authorized attack and stays silent unless explicitly enabled.
            if (e.TruthSource == FingerContactTruthSource.InferredContact && !_acceptsInferred)
            {
                Refuse("unauthorized-source", e);
                return;
            }

            switch (e.Type)
            {
                case FingerContactEventType.Down:
                    ConsumeDown(e);
                    break;
                case FingerContactEventType.Held:
                    ConsumeHeld(e);
                    break;
                case FingerContactEventType.Up:
                    ConsumeUp(e);
                    break;
                case FingerContactEventType.Cancel:
                    ConsumeCancel(e);
                    break;
                default:
                    // Raw Contact pre-debounce notice never attacks a key.
                    Refuse("raw-contact-notice", e);
                    break;
            }
        }

        void ConsumeDown(in FingerContactEvent e)
        {
            var key = EpisodeKey(e.Hand, e.Finger);
            // r8 (hb-20261203 review): per-channel monotonic watermarks.
            // A replayed/late Down (seq <= watermark, or time regression)
            // must produce ZERO notes even after Up closed the episode.
            if (IsStale(key, e))
            {
                Refuse("stale-down", e);
                return;
            }
            if (_openEpisodes.ContainsKey(key))
            {
                // Duplicate Down for a finger that already holds an episode.
                Refuse("duplicate-down", e);
                return;
            }
            if (!_noteByKeyObjectId.TryGetValue(e.ObjectId, out var note))
            {
                Refuse("unknown-key-object", e);
                return;
            }

            _openEpisodes[key] = new Episode { ObjectId = e.ObjectId, Note = note };
            _activeHolderCounts.TryGetValue(note, out var n);
            _activeHolderCounts[note] = n + 1;
            AdvanceWatermarks(key, e);

            RecordOnset(e, note);
        }

        bool IsStale(long key, in FingerContactEvent e)
        {
            if (_channelSequence.TryGetValue(key, out var seq)
                && e.Sequence <= seq) return true;
            if (_channelTime.TryGetValue(key, out var t)
                && e.Time < t) return true;
            return false;
        }

        void AdvanceWatermarks(long key, in FingerContactEvent e)
        {
            _channelSequence[key] = e.Sequence;
            _channelTime[key] = e.Time;
        }

        void ConsumeHeld(in FingerContactEvent e)
        {
            var key = EpisodeKey(e.Hand, e.Finger);
            if (!_openEpisodes.ContainsKey(key))
            {
                Refuse("held-without-episode", e);
                return;
            }
            // Continuation notice: no repeated attack.
        }

        void ConsumeUp(in FingerContactEvent e)
        {
            var key = EpisodeKey(e.Hand, e.Finger);
            if (!_openEpisodes.TryGetValue(key, out var ep))
            {
                Refuse("late-up", e);
                return;
            }
            if (IsStale(key, e))
            {
                Refuse("stale-up", e);
                return;
            }

            _openEpisodes.Remove(key);
            AdvanceWatermarks(key, e);
            _activeHolderCounts[ep.Note]--;

            _ledger.Add(new NoteEvent
            {
                Kind = TerminalKind.NoteOff,
                Note = ep.Note,
                ObjectId = e.ObjectId,
                Hand = e.Hand,
                Finger = e.Finger,
                TruthSource = e.TruthSource,
                Sequence = e.Sequence,
                TimeSeconds = e.Time,
            });
            TerminalCount++;
        }

        void ConsumeCancel(in FingerContactEvent e)
        {
            var key = EpisodeKey(e.Hand, e.Finger);
            if (!_openEpisodes.TryGetValue(key, out var ep))
            {
                Refuse("cancel-without-episode", e);
                return;
            }

            // Cancel closes the addressed (hand,finger) episode only — the
            // other hand's episodes are untouched.
            _openEpisodes.Remove(key);
            _activeHolderCounts[ep.Note]--;

            _ledger.Add(new NoteEvent
            {
                Kind = TerminalKind.Cancelled,
                Note = ep.Note,
                ObjectId = e.ObjectId,
                Hand = e.Hand,
                Finger = e.Finger,
                TruthSource = e.TruthSource,
                Sequence = e.Sequence,
                TimeSeconds = e.Time,
            });
            TerminalCount++;
        }

        /// <summary>Whole-hand release (explicit cancellation entry); closes every open episode of that hand.</summary>
        public void ReleaseHand(FingerContactHand hand, double time, ulong sequence)
        {
            var keys = new List<long>(_openEpisodes.Keys);
            // Sorted for deterministic ledger order in tests and traces.
            keys.Sort();
            foreach (var key in keys)
            {
                if (key >> 8 != (long)hand) continue;
                var ep = _openEpisodes[key];
                _openEpisodes.Remove(key);
                _activeHolderCounts[ep.Note]--;
                _ledger.Add(new NoteEvent
                {
                    Kind = TerminalKind.Cancelled,
                    Note = ep.Note,
                    ObjectId = ep.ObjectId,
                    Hand = hand,
                    Finger = (FingerContactFinger)(key & 0xFF),
                    TruthSource = FingerContactTruthSource.InferredContact, // synthesized closure
                    Sequence = sequence,
                    TimeSeconds = time,
                });
                TerminalCount++;
            }
        }

        void RecordOnset(in FingerContactEvent e, string note)
        {
            var delta = _hasLastOnset ? e.Time - _lastOnsetTime : 0.0;
            _ledger.Add(new NoteEvent
            {
                Kind = TerminalKind.NoteOn,
                Note = note,
                ObjectId = e.ObjectId,
                Hand = e.Hand,
                Finger = e.Finger,
                TruthSource = e.TruthSource,
                Sequence = e.Sequence,
                TimeSeconds = e.Time,
                DeltaFromPreviousOnset = delta,
            });
            _lastOnsetTime = e.Time;
            _hasLastOnset = true;
            OnsetCount++;
        }

        void Refuse(string reason, in FingerContactEvent e)
        {
            _refusals.Add(new Refusal
            {
                Reason = reason,
                InputType = e.Type,
                Sequence = e.Sequence,
                TimeSeconds = e.Time,
            });
        }

        /// <summary>Every onset carries explicit hand+finger identity and a recomputable relative time.</summary>
        public string SummaryLine()
        {
            return $"onsets={OnsetCount} terminals={TerminalCount} refusals={_refusals.Count} " +
                   $"open={_openEpisodes.Count} activeNotes={CountActiveNotes()}";
        }

        int CountActiveNotes()
        {
            int n = 0;
            foreach (var kv in _activeHolderCounts)
                if (kv.Value > 0) n++;
            return n;
        }
    }
}
