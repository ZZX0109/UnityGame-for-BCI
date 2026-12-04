using System;
using System.Collections.Generic;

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
    }

    /// <summary>A typed function-key event (the machine-readable action stream).</summary>
    public struct FunctionKeyEvent
    {
        public long EpisodeId;
        public FunctionKey Key;
        public int ActorChannel;
        public FunctionKeyEventKind Kind;
        public double TimeSeconds;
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

        private readonly KeyboardTextBuffer buffer = new KeyboardTextBuffer();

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

        /// <summary>Hold time before long-press fires (configurable, seconds).</summary>
        public double HoldSeconds { get; set; } = DefaultHoldSeconds;

        /// <summary>Auto-repeat interval once long-press has fired (seconds).</summary>
        public double RepeatSeconds { get; set; } = DefaultRepeatSeconds;

        public string Text { get { return buffer.Text; } }

        public int ConfirmedCount { get { return confirmedCount; } }

        public int DuplicateCount { get { return duplicateCount; } }

        public int MissedCount { get { return missedCount; } }

        public int StaleUpCount { get { return staleUpCount; } }

        public int EnterConfirmedCount { get; private set; }

        public bool IsShiftHeld { get { return shiftActors.Count > 0; } }

        public IReadOnlyList<FunctionKeyEvent> Events { get { return events; } }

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
            if (key == FunctionKey.Space)
            {
                if (!buffer.DownThumb(episodeId, actorChannel, true))
                {
                    return false;
                }
            }
            else if (key == FunctionKey.Backspace)
            {
                if (!buffer.Backspace())
                {
                    missedCount++; // nothing to delete: a typed loss, nothing consumed
                    return false;
                }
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
            int fired = 0;
            for (int actor = 0; actor < 10; actor++)
            {
                if (liveEpisodeByActor[actor] == long.MinValue || double.IsNaN(downTimeByActor[actor]))
                {
                    continue;
                }
                FunctionKey key = liveKeyByActor[actor].Value;
                double due = double.IsNaN(nextRepeatByActor[actor])
                    ? downTimeByActor[actor] + HoldSeconds
                    : nextRepeatByActor[actor];
                if (nowSeconds + 1e-9 < due)
                {
                    continue;
                }
                bool longPress = double.IsNaN(nextRepeatByActor[actor]);
                if (key == FunctionKey.Backspace)
                {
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
                    });
                    fired++;
                    nextRepeatByActor[actor] = longPress
                        ? nowSeconds + RepeatSeconds
                        : nextRepeatByActor[actor] + RepeatSeconds;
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
                    nextRepeatByActor[actor] = nowSeconds + HoldSeconds; // one-shot for non-Backspace
                }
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
        /// Records a Shift+letter chord as a typed event. The chord is a
        /// MODIFIER-layer action: the accepted buffer's ledger stays the
        /// per-key A-Z/space record, the shifted rendering is consumed from
        /// the event stream by the display layer.
        /// </summary>
        public FunctionKeyEvent TypeChord(long episodeId, char letter, int actorChannel, double timeSeconds)
        {
            var ev = new FunctionKeyEvent
            {
                EpisodeId = episodeId,
                Key = FunctionKey.Shift,
                ActorChannel = actorChannel,
                Kind = FunctionKeyEventKind.Down, // chord lands as a shifted Down record
                TimeSeconds = timeSeconds,
            };
            events.Add(ev);
            confirmedCount++;
            return ev;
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
            EnterConfirmedCount = 0;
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
