using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    /// <summary>
    /// Rehomed H12 piano note ledger. Consumes already-authorized public
    /// Host events (Down/Held/Up/Cancel) without owning a contact state
    /// machine and records each actual hand/finger episode.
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
            public ulong OnsetSequence;
            public double TimeSeconds;
            public double DurationSeconds;
            /// <summary>Set at export: seconds since the previous NoteOn (0 for the first).</summary>
            public double DeltaFromPreviousOnset;
            /// <summary>True when this pitch has a prior accepted onset in the same run.</summary>
            public bool HasPreviousSameNoteOnset;
            /// <summary>Onset-to-onset interval for this pitch, independent of which finger played it.</summary>
            public double RepeatIntervalSeconds;
            /// <summary>True when another note episode was still held at this onset.</summary>
            public bool OverlapsHeldNote;
            /// <summary>Seconds from the earliest still-held onset; zero when there is no overlap.</summary>
            public double OffsetFromEarliestHeldOnsetSeconds;
            public bool HasFrameContext;
            public long Epoch;
            public long Revision;
            public string InputSource;
            public string PoseControlSource;
            public bool IsMeasured;
            public bool AssistanceActive;
        }

        /// <summary>A silently refused input (duplicate, late, unknown key, unauthorized source).</summary>
        public sealed class Refusal
        {
            public string Reason;
            public FingerContactEventType InputType;
            public ulong Sequence;
            public double TimeSeconds;
            public FingerContactHand Hand;
            public FingerContactFinger Finger;
            public int ObjectId;
            public FingerContactTruthSource TruthSource;
        }

        /// <summary>One raw Host event and the piano consumer's decision.</summary>
        public sealed class RawInputEvent
        {
            public string Decision;
            public bool Applied;
            public bool EventValid;
            public string RefusalReason;
            public ulong EpisodeId;
            public FingerContactEventType Type;
            public FingerContactHand Hand;
            public FingerContactFinger Finger;
            public int ObjectId;
            public Vector3 Point;
            public Vector3 Normal;
            public double TimeSeconds;
            public ulong Sequence;
            public FingerContactTruthSource TruthSource;
            public FingerContactCancelReason CancelReason;
            public bool HasFrameContext;
            public double FrameTimestamp;
            public long Epoch;
            public long Revision;
            public string InputSource;
            public string PoseControlSource;
            public bool IsMeasured;
            public bool AssistanceActive;
            public bool SourceChanged;
        }

        struct Episode
        {
            public int ObjectId;
            public string Note;
            public ulong OnsetSequence;
            public double OnsetTime;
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
        readonly Dictionary<string, double> _lastOnsetTimeByNote =
            new Dictionary<string, double>(StringComparer.Ordinal);
        readonly List<RawInputEvent> _rawInput = new List<RawInputEvent>();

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
        public IReadOnlyList<RawInputEvent> RawInput => _rawInput;
        public int OnsetCount { get; private set; }
        public int TerminalCount { get; private set; }

        public bool IsNoteActive(string note) =>
            _activeHolderCounts.TryGetValue(note, out var n) && n > 0;

        static long EpisodeKey(FingerContactHand hand, FingerContactFinger finger) =>
            ((long)hand << 8) | (long)(int)finger;

        /// <summary>
        /// Processes one authorized batch in order. Unknown keys, predicted
        /// sources, duplicate/late events are refused silently: no fake note.
        /// </summary>
        public void ConsumeAuthorizedEvents(IReadOnlyList<FingerContactEvent> events)
        {
            if (events == null) return;
            for (int i = 0; i < events.Count; i++)
                Consume(events[i], default);
        }

        public void ConsumeAuthorizedEvents(IReadOnlyList<FingerContactEvent> events,
            IReadOnlyList<FingertipEventContext> contexts)
        {
            if (events == null) return;
            for (int i = 0; i < events.Count; i++)
                Consume(events[i], contexts != null && i < contexts.Count ? contexts[i] : default);
        }

        void Consume(in FingerContactEvent e, in FingertipEventContext context)
        {
            ulong episodeId = ResolveEpisodeId(e);
            int refusalCountBefore = _refusals.Count;
            int onsetCountBefore = OnsetCount;
            int terminalCountBefore = TerminalCount;
            if (!Enum.IsDefined(typeof(FingerContactEventType), e.Type) ||
                !Enum.IsDefined(typeof(FingerContactHand), e.Hand) ||
                !Enum.IsDefined(typeof(FingerContactFinger), e.Finger) ||
                !Enum.IsDefined(typeof(FingerContactTruthSource), e.TruthSource) ||
                !Enum.IsDefined(typeof(FingerContactCancelReason), e.CancelReason) ||
                e.ObjectId <= 0 || e.Sequence == 0 || !IsFinite(e.Time) ||
                !IsFinite(e.Point) || !IsFinite(e.Normal))
            {
                Refuse("invalid-host-event", e);
                RecordRawInput(e, context, episodeId, "rejected", false,
                    _refusals[_refusals.Count - 1].Reason);
                return;
            }
            // Provenance gate: inferred (predicted) contact is not an
            // authorized attack and stays silent unless explicitly enabled.
            if (e.TruthSource == FingerContactTruthSource.InferredContact && !_acceptsInferred)
            {
                Refuse("unauthorized-source", e);
                RecordRawInput(e, context, episodeId, "rejected", false,
                    _refusals[_refusals.Count - 1].Reason);
                return;
            }

            switch (e.Type)
            {
                case FingerContactEventType.Down:
                    ConsumeDown(e, context);
                    break;
                case FingerContactEventType.Held:
                    ConsumeHeld(e);
                    break;
                case FingerContactEventType.Up:
                    ConsumeUp(e, context);
                    break;
                case FingerContactEventType.Cancel:
                    ConsumeCancel(e, context);
                    break;
                case FingerContactEventType.Contact:
                    // A Host candidate precedes debounce acceptance. It is
                    // not an accepted note attack, but remains in the raw trace.
                    RecordRawInput(e, context, episodeId, "candidate", false,
                        "host_fsm_debounce_pending");
                    return;
                default:
                    Refuse("unsupported-event-type", e);
                    break;
            }

            bool rejected = _refusals.Count > refusalCountBefore;
            bool applied = OnsetCount != onsetCountBefore ||
                TerminalCount != terminalCountBefore;
            RecordRawInput(e, context, episodeId, rejected ? "rejected" : "accepted",
                applied, rejected ? _refusals[_refusals.Count - 1].Reason : string.Empty);
        }

        ulong ResolveEpisodeId(in FingerContactEvent e)
        {
            if (e.Type == FingerContactEventType.Down) return e.Sequence;
            if (!Enum.IsDefined(typeof(FingerContactHand), e.Hand) ||
                !Enum.IsDefined(typeof(FingerContactFinger), e.Finger)) return 0;
            return _openEpisodes.TryGetValue(EpisodeKey(e.Hand, e.Finger), out Episode episode)
                ? episode.OnsetSequence : 0;
        }

        void RecordRawInput(in FingerContactEvent e, in FingertipEventContext context,
            ulong episodeId, string decision, bool applied, string refusalReason)
        {
            bool eventValid = Enum.IsDefined(typeof(FingerContactEventType), e.Type) &&
                Enum.IsDefined(typeof(FingerContactHand), e.Hand) &&
                Enum.IsDefined(typeof(FingerContactFinger), e.Finger) &&
                Enum.IsDefined(typeof(FingerContactTruthSource), e.TruthSource) &&
                Enum.IsDefined(typeof(FingerContactCancelReason), e.CancelReason) &&
                e.ObjectId > 0 && e.Sequence != 0 && IsFinite(e.Time) &&
                IsFinite(e.Point) && IsFinite(e.Normal);
            _rawInput.Add(new RawInputEvent
            {
                Decision = decision,
                Applied = applied,
                EventValid = eventValid,
                RefusalReason = refusalReason ?? string.Empty,
                EpisodeId = episodeId,
                Type = e.Type,
                Hand = e.Hand,
                Finger = e.Finger,
                ObjectId = e.ObjectId,
                Point = e.Point,
                Normal = e.Normal,
                TimeSeconds = e.Time,
                Sequence = e.Sequence,
                TruthSource = e.TruthSource,
                CancelReason = e.CancelReason,
                HasFrameContext = context.HasFrameContext,
                FrameTimestamp = context.Timestamp,
                Epoch = context.Epoch,
                Revision = context.Revision,
                InputSource = context.InputSource,
                PoseControlSource = context.PoseControlSource,
                IsMeasured = context.IsMeasured,
                AssistanceActive = context.AssistanceActive,
                SourceChanged = context.SourceChanged,
            });
        }

        void ConsumeDown(in FingerContactEvent e, in FingertipEventContext context)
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
            if (_hasLastOnset && e.Time < _lastOnsetTime)
            {
                Refuse("non-monotonic-onset-time", e);
                return;
            }
            if (!_noteByKeyObjectId.TryGetValue(e.ObjectId, out var note))
            {
                Refuse("unknown-key-object", e);
                return;
            }

            bool overlapsHeldNote = false;
            double earliestHeldOnset = e.Time;
            foreach (Episode active in _openEpisodes.Values)
            {
                if (!overlapsHeldNote || active.OnsetTime < earliestHeldOnset)
                    earliestHeldOnset = active.OnsetTime;
                overlapsHeldNote = true;
            }
            double overlapOffset = overlapsHeldNote
                ? Math.Max(0d, e.Time - earliestHeldOnset)
                : 0d;

            _openEpisodes[key] = new Episode
            {
                ObjectId = e.ObjectId,
                Note = note,
                OnsetSequence = e.Sequence,
                OnsetTime = e.Time,
            };
            _activeHolderCounts.TryGetValue(note, out var n);
            _activeHolderCounts[note] = n + 1;
            AdvanceWatermarks(key, e);

            RecordOnset(e, note, context, overlapsHeldNote, overlapOffset);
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
            if (!_openEpisodes.TryGetValue(key, out Episode ep) || ep.ObjectId != e.ObjectId ||
                IsStale(key, e))
            {
                Refuse("held-without-episode", e);
                return;
            }
            // Continuation notice: no repeated attack.
            AdvanceWatermarks(key, e);
        }

        void ConsumeUp(in FingerContactEvent e, in FingertipEventContext context)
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
            if (e.ObjectId != ep.ObjectId)
            {
                Refuse("up-object-mismatch", e);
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
                OnsetSequence = ep.OnsetSequence,
                TimeSeconds = e.Time,
                DurationSeconds = Math.Max(0d, e.Time - ep.OnsetTime),
                HasFrameContext = context.HasFrameContext,
                Epoch = context.Epoch,
                Revision = context.Revision,
                InputSource = context.InputSource,
                PoseControlSource = context.PoseControlSource,
                IsMeasured = context.IsMeasured,
                AssistanceActive = context.AssistanceActive,
            });
            TerminalCount++;
        }

        void ConsumeCancel(in FingerContactEvent e, in FingertipEventContext context)
        {
            var key = EpisodeKey(e.Hand, e.Finger);
            if (!_openEpisodes.TryGetValue(key, out var ep))
            {
                Refuse("cancel-without-episode", e);
                return;
            }
            if (e.ObjectId != ep.ObjectId)
            {
                Refuse("cancel-object-mismatch", e);
                return;
            }
            if (IsStale(key, e))
            {
                Refuse("stale-cancel", e);
                return;
            }

            // Cancel closes the addressed (hand,finger) episode only — the
            // other hand's episodes are untouched.
            _openEpisodes.Remove(key);
            AdvanceWatermarks(key, e);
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
                OnsetSequence = ep.OnsetSequence,
                TimeSeconds = e.Time,
                DurationSeconds = Math.Max(0d, e.Time - ep.OnsetTime),
                HasFrameContext = context.HasFrameContext,
                Epoch = context.Epoch,
                Revision = context.Revision,
                InputSource = context.InputSource,
                PoseControlSource = context.PoseControlSource,
                IsMeasured = context.IsMeasured,
                AssistanceActive = context.AssistanceActive,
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
                    OnsetSequence = ep.OnsetSequence,
                    TimeSeconds = time,
                    DurationSeconds = Math.Max(0d, time - ep.OnsetTime),
                });
                TerminalCount++;
            }
        }

        void RecordOnset(in FingerContactEvent e, string note,
            in FingertipEventContext context, bool overlapsHeldNote,
            double offsetFromEarliestHeldOnset)
        {
            var delta = _hasLastOnset ? e.Time - _lastOnsetTime : 0.0;
            bool hasPreviousSameNoteOnset = _lastOnsetTimeByNote.TryGetValue(
                note, out double previousSameNoteOnset);
            _ledger.Add(new NoteEvent
            {
                Kind = TerminalKind.NoteOn,
                Note = note,
                ObjectId = e.ObjectId,
                Hand = e.Hand,
                Finger = e.Finger,
                TruthSource = e.TruthSource,
                Sequence = e.Sequence,
                OnsetSequence = e.Sequence,
                TimeSeconds = e.Time,
                DeltaFromPreviousOnset = delta,
                HasPreviousSameNoteOnset = hasPreviousSameNoteOnset,
                RepeatIntervalSeconds = hasPreviousSameNoteOnset
                    ? e.Time - previousSameNoteOnset : 0d,
                OverlapsHeldNote = overlapsHeldNote,
                OffsetFromEarliestHeldOnsetSeconds = offsetFromEarliestHeldOnset,
                HasFrameContext = context.HasFrameContext,
                Epoch = context.Epoch,
                Revision = context.Revision,
                InputSource = context.InputSource,
                PoseControlSource = context.PoseControlSource,
                IsMeasured = context.IsMeasured,
                AssistanceActive = context.AssistanceActive,
            });
            _lastOnsetTime = e.Time;
            _hasLastOnset = true;
            _lastOnsetTimeByNote[note] = e.Time;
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
                Hand = e.Hand,
                Finger = e.Finger,
                ObjectId = e.ObjectId,
                TruthSource = e.TruthSource,
            });
        }

        static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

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
