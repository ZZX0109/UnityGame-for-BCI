using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>The function keys of the GLM-H12-103 layer.</summary>
    public enum FunctionKey
    {
        Space = 0,
        Backspace = 1,
        Enter = 2,
        Shift = 3,
    }

    /// <summary>Kind of a typed function-key event.</summary>
    public enum FunctionKeyEventKind
    {
        Down = 0,
        Up = 1,
        LongPressFired = 2,
        AutoRepeat = 3,
        Cancelled = 4,
    }

    /// <summary>Why a live episode was cancelled (rework 6).</summary>
    public enum CancelReason
    {
        None = 0,
        TrackingLoss = 1,
        SourceSwitch = 2,
        TargetSwitch = 3,
    }

    /// <summary>A typed function-key event (the machine-readable action stream).</summary>
    public struct FunctionKeyEvent
    {
        public long EpisodeId;
        public FunctionKey Key;
        public int ActorChannel;
        public FunctionKeyEventKind Kind;
        public double TimeSeconds;

        /// <summary>
        /// The FINAL character this event contributed (e.g. the shifted
        /// letter of a chord, the deleted character of a Backspace); ' '
        /// when the event carries no character.
        /// </summary>
        public char Character;

        /// <summary>
        /// Rework 7 ledger — the ORIGINAL key the operator intended, kept
        /// separately from <see cref="Character"/>: a chord records the
        /// unshifted letter here ('z') while <see cref="Character"/> holds
        /// the shifted result ('Z'); Space records ' '. '\0' when the
        /// event has no original key (Backspace/Enter).
        /// </summary>
        public char OriginalKey;

        /// <summary>
        /// Rework 7 ledger — Backspace events only: the full buffer text
        /// BEFORE the deletion (correction linkage; null on other events).
        /// </summary>
        public string TextBefore;

        /// <summary>
        /// Rework 7 ledger — Backspace events only: the buffer text AFTER
        /// the deletion (the final-text record a replay reconciles
        /// against; null on other events).
        /// </summary>
        public string TextAfter;

        /// <summary>The cancel reason (Cancelled events only; None otherwise).</summary>
        public CancelReason Reason;
    }

    /// <summary>
    /// GLM-H12-103: the FUNCTION-KEY layer of the ten-finger keyboard —
    /// Space, Backspace, Enter, Shift, long-press with auto-repeat and the
    /// Shift+letter chord — built ON TOP of the accepted H12-101/102 shared
    /// types (KeyboardTextBuffer / KeyboardContactIngress / KeyboardLab)
    /// instead of a second contact system.
    ///
    /// Layering (honest seams):
    ///  - Space is routed through the ACCEPTED buffer thumb channel
    ///    (DownThumb/UpThumb) — the space character lands in the real
    ///    buffer text, no duplicate text store.
    ///  - Backspace calls the ACCEPTED buffer's Backspace() on every
    ///    confirmed tap AND on every auto-repeat tick — real deletions,
    ///    each one emitted as a typed event.
    ///  - Enter is an ACTION key: the accepted buffer stores only A-Z and
    ///    space, so Enter is exposed as a confirmed event count + event
    ///    stream for the scene layer to map onto newline/submit (the
    ///    buffer is accepted code and is not modified here).
    ///  - Shift is a hold latch: while ANY actor holds Shift, chords apply.
    ///    ApplyChord is the pure case-mapping of the chord; TypeChord
    ///    records the chord as a typed event (display layer decides the
    ///    final text rendering — the accepted buffer is a per-key ledger
    ///    of A-Z/space, not a case-aware text store).
    ///
    /// Episode discipline mirrors the accepted ingress: an episode id is
    /// terminal across ALL keys once consumed (cross-key theft refusal),
    /// an actor channel holds at most one live episode, stale Ups are
    /// counted no-ops, and every refusal path is transactional.
    /// </summary>
    public sealed class GLMH12103Runtime
    {
        /// <summary>Default hold time before auto-repeat kicks in (seconds).</summary>
        public const double DefaultHoldSeconds = 0.5;

        /// <summary>Default interval between auto-repeat firings (seconds).</summary>
        public const double DefaultRepeatSeconds = 0.15;

        private readonly KeyboardTextBuffer buffer;

        public GLMH12103Runtime()
            : this(new KeyboardTextBuffer())
        {
        }

        /// <summary>Builds the function-key layer over one shared text ledger.</summary>
        public GLMH12103Runtime(KeyboardTextBuffer sharedBuffer)
        {
            buffer = sharedBuffer ?? throw new ArgumentNullException(nameof(sharedBuffer));
        }

        public KeyboardTextBuffer SharedBuffer => buffer;

        /// <summary>Live episode per actor channel (any key); long.MinValue = idle.</summary>
        private readonly long[] liveEpisodeByActor = Fill(long.MinValue, 10);

        /// <summary>The key an actor's live episode holds.</summary>
        private readonly FunctionKey?[] liveKeyByActor = new FunctionKey?[10];

        /// <summary>Actors currently holding SHIFT (any one of them latches it).</summary>
        private readonly HashSet<int> shiftActors = new HashSet<int>();

        /// <summary>Down time of the actor's live episode (for long-press).</summary>
        private readonly double[] downTimeByActor = FillDouble(double.NaN, 10);

        /// <summary>Next auto-repeat due time per actor (NaN = not scheduled).</summary>
        private readonly double[] nextRepeatByActor = FillDouble(double.NaN, 10);

        private readonly HashSet<long> consumedEpisodes = new HashSet<long>();
        private readonly List<FunctionKeyEvent> events = new List<FunctionKeyEvent>();

        private int confirmedCount;
        private int duplicateCount;
        private int missedCount;
        private int staleUpCount;
        private int cancelledCount;

        private double holdSeconds = DefaultHoldSeconds;
        private double repeatSeconds = DefaultRepeatSeconds;

        /// <summary>
        /// Chronology watermark (rework 6): the time of the most recently
        /// ADMITTED observation — a successful Down/Up/TypeChord/Cancel, or
        /// a Tick that actually fired. Every new observation must be finite
        /// and at/after this watermark; a backward reading is refused
        /// transactionally (no state, no event). Equal times are admitted
        /// (non-strict: separate input devices may report within one clock
        /// tick). A no-op Tick admits the reading but advances nothing.
        /// Reset returns it to -Infinity.
        /// </summary>
        private double timeWatermark = double.NegativeInfinity;

        /// <summary>
        /// Hold time before long-press fires. Must be finite and &gt; 0;
        /// invalid assignments are refused (the previous value survives).
        /// </summary>
        public double HoldSeconds
        {
            get { return holdSeconds; }
            set
            {
                if (IsFiniteTime(value) && value > 0)
                {
                    holdSeconds = value;
                }
            }
        }

        /// <summary>
        /// Auto-repeat interval once long-press has fired. Must be finite
        /// and &gt; 0; invalid assignments are refused.
        /// </summary>
        public double RepeatSeconds
        {
            get { return repeatSeconds; }
            set
            {
                if (IsFiniteTime(value) && value > 0)
                {
                    repeatSeconds = value;
                }
            }
        }

        public string Text { get { return buffer.Text; } }

        public int ConfirmedCount { get { return confirmedCount; } }

        public int DuplicateCount { get { return duplicateCount; } }

        public int MissedCount { get { return missedCount; } }

        public int StaleUpCount { get { return staleUpCount; } }

        public int CancelledCount { get { return cancelledCount; } }

        public int EnterConfirmedCount { get; private set; }

        public bool IsShiftHeld { get { return shiftActors.Count > 0; } }

        /// <summary>Immutable snapshot of the typed event stream.</summary>
        public IReadOnlyList<FunctionKeyEvent> Events
        {
            get
            {
                var copy = new FunctionKeyEvent[events.Count];
                for (int i = 0; i < copy.Length; i++) copy[i] = events[i];
                return copy;
            }
        }

        /// <summary>Whether the actor currently holds a live episode (any key).</summary>
        public bool IsHeld(int actorChannel)
        {
            return liveEpisodeByActor[actorChannel] != long.MinValue;
        }

        /// <summary>
        /// Handles a function-key DOWN. The episode id is terminal across
        /// all keys; the actor holds at most one key at a time. Space
        /// appends a real space through the accepted buffer's thumb
        /// channel; Backspace deletes one character immediately; Enter is
        /// counted as an action; Shift latches while held.
        /// </summary>
        public bool Down(long episodeId, FunctionKey key, int actorChannel, double timeSeconds)
        {
            if (actorChannel < 0 || actorChannel >= 10)
            {
                missedCount++;
                return false;
            }
            if (!AdmitsObservation(timeSeconds))
            {
                missedCount++; // non-finite or backward: can never drive the repeat clock
                return false;
            }
            if (!Enum.IsDefined(typeof(FunctionKey), key))
            {
                missedCount++; // a cast-through enum value is not a key: typed miss
                return false;
            }
            if (episodeId == long.MinValue)
            {
                missedCount++; // the idle sentinel can never name a live episode
                return false;
            }
            if (consumedEpisodes.Contains(episodeId))
            {
                duplicateCount++;
                return false;
            }
            if (IsHeld(actorChannel))
            {
                duplicateCount++; // the actor already holds an active episode
                return false;
            }

            // Transactionality precondition: the buffer must accept the
            // routed action before any state is committed.
            string textBefore = null, textAfter = null;
            char deletedChar = '\0';
            if (key == FunctionKey.Space)
            {
                if (!buffer.DownThumb(episodeId, actorChannel, true))
                {
                    return false;
                }
            }
            else if (key == FunctionKey.Backspace)
            {
                textBefore = buffer.Text; // r7 correction ledger: full before snapshot
                if (!buffer.Backspace())
                {
                    missedCount++; // nothing to delete: a typed loss, nothing consumed
                    return false;
                }
                textAfter = buffer.Text;
                deletedChar = textBefore.Length > 0
                    ? textBefore[textBefore.Length - 1]
                    : '\0';
            }
            else if (key == FunctionKey.Enter)
            {
                EnterConfirmedCount++;
            }
            // Shift needs no external effect — the hold latch below IS the state.

            consumedEpisodes.Add(episodeId);
            liveEpisodeByActor[actorChannel] = episodeId;
            liveKeyByActor[actorChannel] = key;
            downTimeByActor[actorChannel] = timeSeconds;
            nextRepeatByActor[actorChannel] = double.NaN;
            timeWatermark = timeSeconds; // the admitted Down advances the chronology
            if (key == FunctionKey.Shift)
            {
                shiftActors.Add(actorChannel); // the hold IS the latch
            }
            confirmedCount++;
            events.Add(new FunctionKeyEvent
            {
                EpisodeId = episodeId,
                Key = key,
                ActorChannel = actorChannel,
                Kind = FunctionKeyEventKind.Down,
                TimeSeconds = timeSeconds,
                // r7 ledger: Space contributes ' ' (original ' ' → final ' ');
                // Backspace carries the deleted character + before/after text.
                OriginalKey = key == FunctionKey.Space ? ' ' : '\0',
                Character = key == FunctionKey.Backspace ? deletedChar : (key == FunctionKey.Space ? ' ' : '\0'),
                TextBefore = textBefore,
                TextAfter = textAfter,
            });
            return true;
        }

        /// <summary>
        /// Handles a function-key UP. Only the Up carrying the actor's LIVE
        /// episode id releases it; stale Ups are counted no-ops.
        /// </summary>
        public bool Up(long episodeId, FunctionKey key, int actorChannel, double timeSeconds)
        {
            if (actorChannel < 0 || actorChannel >= 10)
            {
                staleUpCount++;
                return false;
            }
            if (!AdmitsObservation(timeSeconds))
            {
                staleUpCount++; // invalid/backward release: the hold is preserved, no event
                return false;
            }
            long liveId = liveEpisodeByActor[actorChannel];
            if (liveId == long.MinValue || liveId != episodeId || liveKeyByActor[actorChannel] != key)
            {
                staleUpCount++;
                return false;
            }
            liveEpisodeByActor[actorChannel] = long.MinValue;
            liveKeyByActor[actorChannel] = null;
            downTimeByActor[actorChannel] = double.NaN;
            nextRepeatByActor[actorChannel] = double.NaN;
            timeWatermark = timeSeconds; // the admitted Up advances the chronology
            if (key == FunctionKey.Shift)
            {
                shiftActors.Remove(actorChannel);
            }
            else if (key == FunctionKey.Space)
            {
                buffer.UpThumb(episodeId); // release the accepted buffer's thumb channel slot
            }
            events.Add(new FunctionKeyEvent
            {
                EpisodeId = episodeId,
                Key = key,
                ActorChannel = actorChannel,
                Kind = FunctionKeyEventKind.Up,
                TimeSeconds = timeSeconds,
            });
            return true;
        }

        /// <summary>
        /// Advances long-press/auto-repeat for the actor's live Backspace
        /// (and fires one-shot LongPressFired for other keys). Tick is
        /// idempotent per call: each due firing is emitted exactly once and
        /// the next due time moves strictly forward. An Up cancels the
        /// schedule (no repeat after release).
        /// </summary>
        public int Tick(double nowSeconds)
        {
            if (!AdmitsObservation(nowSeconds))
            {
                return 0; // a non-finite/backward clock reading fires nothing and poisons nothing
            }
            int fired = 0;
            for (int actor = 0; actor < 10; actor++)
            {
                if (liveEpisodeByActor[actor] == long.MinValue || double.IsNaN(downTimeByActor[actor]))
                {
                    continue;
                }
                FunctionKey key = liveKeyByActor[actor].Value;
                double due = double.IsNaN(nextRepeatByActor[actor])
                    ? downTimeByActor[actor] + holdSeconds
                    : nextRepeatByActor[actor];
                if (nowSeconds + 1e-9 < due)
                {
                    continue;
                }
                bool longPress = double.IsNaN(nextRepeatByActor[actor]);
                if (key == FunctionKey.Backspace)
                {
                    string textBefore = buffer.Text; // r7 correction ledger
                    if (!buffer.Backspace())
                    {
                        // The text is exhausted: stop scheduling repeats.
                        nextRepeatByActor[actor] = double.NaN;
                        continue;
                    }
                    events.Add(new FunctionKeyEvent
                    {
                        EpisodeId = liveEpisodeByActor[actor],
                        Key = key,
                        ActorChannel = actor,
                        Kind = longPress ? FunctionKeyEventKind.LongPressFired : FunctionKeyEventKind.AutoRepeat,
                        TimeSeconds = nowSeconds,
                        OriginalKey = '\0',
                        Character = textBefore.Length > 0 ? textBefore[textBefore.Length - 1] : '\0',
                        TextBefore = textBefore,
                        TextAfter = buffer.Text,
                    });
                    fired++;
                    nextRepeatByActor[actor] = longPress
                        ? nowSeconds + repeatSeconds
                        : nextRepeatByActor[actor] + repeatSeconds;
                    // If the repeat clock fell behind (stalled ticks), keep
                    // firing one per Tick call — never burst-delete.
                    if (nextRepeatByActor[actor] < nowSeconds)
                    {
                        nextRepeatByActor[actor] = nowSeconds + RepeatSeconds;
                    }
                }
                else if (longPress)
                {
                    events.Add(new FunctionKeyEvent
                    {
                        EpisodeId = liveEpisodeByActor[actor],
                        Key = key,
                        ActorChannel = actor,
                        Kind = FunctionKeyEventKind.LongPressFired,
                        TimeSeconds = nowSeconds,
                    });
                    fired++;
                    nextRepeatByActor[actor] = nowSeconds + holdSeconds; // one-shot for non-Backspace
                }
            }
            if (fired > 0)
            {
                timeWatermark = nowSeconds; // fired events are admitted observations
            }
            return fired;
        }

        /// <summary>
        /// The pure Shift+letter chord mapping: Shift held → upper case,
        /// otherwise lower case. Non-letters pass through unchanged.
        /// </summary>
        public char ApplyChord(char letter)
        {
            return IsShiftHeld ? char.ToUpperInvariant(letter) : char.ToLowerInvariant(letter);
        }

        /// <summary>
        /// Types a Shift+letter chord: the chord REQUIRES the Shift latch
        /// to be held (a chord without Shift is a typed miss), maps the
        /// letter through <see cref="ApplyChord"/>, and routes the FINAL
        /// character into the ACCEPTED KeyboardTextBuffer as a Down/Up
        /// episode pair on the caller-supplied episode id — the buffer
        /// text is the single ledger; the event stream records the same
        /// character. Refusals are transactional (nothing consumed).
        /// </summary>
        public bool TypeChord(long episodeId, char letter, int actorChannel, double timeSeconds)
        {
            if (actorChannel < 0 || actorChannel >= 10)
            {
                missedCount++; // out-of-range actor: typed loss
                return false;
            }
            if (!AdmitsObservation(timeSeconds))
            {
                missedCount++; // a non-finite/backward timestamp can never drive the timeline
                return false;
            }
            if (!IsShiftHeld)
            {
                missedCount++; // a chord without the modifier is a typed loss
                return false;
            }
            if (IsHeld(actorChannel))
            {
                missedCount++; // one live episode per actor: the Shift holder cannot also chord
                return false;
            }
            char upper = char.ToUpperInvariant(letter);
            if (upper < 'A' || upper > 'Z')
            {
                missedCount++; // a non A-Z chord is a typed loss, never an exception
                return false;
            }
            char final = ApplyChord(letter);
            char declared = upper;
            var finger = KeyboardLab.FingerFor(declared);
            // The accepted buffer re-classifies every probe through the
            // frozen seam, so the chord probe is the letter key's REAL
            // plane center (n=0) — a positional truth consistent with the
            // declaration, not a synthetic zero probe.
            Vector2 center = KeyboardLab.KeyCenterMeters(declared);
            var probe = new Vector3(center.x, center.y, 0f);
            if (!buffer.Down(episodeId, declared, finger, probe, true))
            {
                return false; // transactional: the buffer refused (busy finger)
            }
            buffer.Up(finger, episodeId);
            confirmedCount++;
            timeWatermark = timeSeconds; // the admitted chord advances the chronology
            events.Add(new FunctionKeyEvent
            {
                EpisodeId = episodeId,
                Key = FunctionKey.Shift,
                ActorChannel = actorChannel,
                Kind = FunctionKeyEventKind.Down,
                TimeSeconds = timeSeconds,
                Character = final,
                OriginalKey = letter, // r7 ledger: the unshifted intent, kept apart from the final char
            });
            return true;
        }

        /// <summary>
        /// Cancels ONE live actor's episode (tracking loss / source switch):
        /// releases the hold, stops any pending repeat, records the hold as
        /// a typed Cancelled event with its reason, and leaves every other
        /// actor and the accumulated text intact. A stale/unknown actor or
        /// an invalid reason is a typed no-op refusal.
        /// </summary>
        public bool Cancel(int actorChannel, CancelReason reason, double timeSeconds)
        {
            if (actorChannel < 0 || actorChannel >= 10 ||
                (reason != CancelReason.TrackingLoss && reason != CancelReason.SourceSwitch &&
                 reason != CancelReason.TargetSwitch))
            {
                return false;
            }
            if (!AdmitsObservation(timeSeconds))
            {
                return false; // invalid/backward cancel time: nothing released
            }
            long liveId = liveEpisodeByActor[actorChannel];
            if (liveId == long.MinValue)
            {
                return false; // nothing live to cancel
            }
            FunctionKey key = liveKeyByActor[actorChannel].Value;
            liveEpisodeByActor[actorChannel] = long.MinValue;
            liveKeyByActor[actorChannel] = null;
            downTimeByActor[actorChannel] = double.NaN;
            nextRepeatByActor[actorChannel] = double.NaN;
            timeWatermark = timeSeconds;
            if (key == FunctionKey.Shift)
            {
                shiftActors.Remove(actorChannel); // the latch must not outlive a cancelled hold
            }
            else if (key == FunctionKey.Space)
            {
                buffer.UpThumb(liveId); // release the accepted buffer's thumb channel slot
            }
            cancelledCount++;
            events.Add(new FunctionKeyEvent
            {
                EpisodeId = liveId,
                Key = key,
                ActorChannel = actorChannel,
                Kind = FunctionKeyEventKind.Cancelled,
                TimeSeconds = timeSeconds,
                Reason = reason,
            });
            return true;
        }

        /// <summary>Typed diagnostic counters (family receipt shape).</summary>
        public void Counters(out int confirmed, out int duplicate, out int missed, out int staleUp)
        {
            confirmed = confirmedCount;
            duplicate = duplicateCount;
            missed = missedCount;
            staleUp = staleUpCount;
        }

        /// <summary>Clears ALL state including the routed buffer text.</summary>
        public void Reset()
        {
            buffer.Reset();
            for (int i = 0; i < 10; i++)
            {
                liveEpisodeByActor[i] = long.MinValue;
                liveKeyByActor[i] = null;
                downTimeByActor[i] = double.NaN;
                nextRepeatByActor[i] = double.NaN;
            }
            shiftActors.Clear();
            consumedEpisodes.Clear();
            events.Clear();
            confirmedCount = 0;
            duplicateCount = 0;
            missedCount = 0;
            staleUpCount = 0;
            cancelledCount = 0;
            timeWatermark = double.NegativeInfinity;
            EnterConfirmedCount = 0;
        }

        static bool IsFiniteTime(double seconds)
        {
            return !double.IsNaN(seconds) && !double.IsInfinity(seconds);
        }

        /// <summary>
        /// The rework-6 chronology gate: an observation is admitted only if
        /// it is finite and at/after the watermark (non-strict — equal
        /// times are admitted; backward readings are refused).
        /// </summary>
        bool AdmitsObservation(double timeSeconds)
        {
            return IsFiniteTime(timeSeconds) && timeSeconds >= timeWatermark;
        }

        static long[] Fill(long value, int n)
        {
            var a = new long[n];
            for (int i = 0; i < n; i++)
            {
                a[i] = value;
            }
            return a;
        }

        static double[] FillDouble(double value, int n)
        {
            var a = new double[n];
            for (int i = 0; i < n; i++)
            {
                a[i] = value;
            }
            return a;
        }
    }
}
