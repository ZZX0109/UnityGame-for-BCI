using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-102 (rework 1): ten-finger keyboard input arbitration with
    /// episode-aware terminal identity. Every hold is an EPISODE with a
    /// monotonic id and acquisition time; a release carries the episode id it
    /// intends to terminate, so a delayed/stale release for an old episode
    /// can never terminate a re-acquired hold of the same finger+key.
    ///
    /// Conflict rule (frozen): a press is granted only when the claiming
    /// finger is FREE and the target key is not held by another finger.
    /// Every request yields exactly one typed outcome; granted + refused +
    /// stale-released counts sum to the explicit request denominator.
    ///
    /// Naming note (r6): the "TenFinger" label is the task title. The
    /// arbitrated layout is the SHARED 8-finger KeyboardLab.Finger enum
    /// (standard touch typing — thumbs are not letter fingers) inherited
    /// from the accepted H12-101 shared types; extending it to ten would
    /// ripple through accepted H12-101 code and the frozen keyboard
    /// geometry. The arbiter is layout-generic over the enum's range.
    ///
    /// Rework r7 (kimi-k3 review): TEN-DIGIT coverage is now explicit.
    /// A <see cref="HandDigit"/> axis (all 10 digits incl. both thumbs)
    /// maps onto the arbiter: letter digits keep their KeyboardLab.Finger
    /// channels; each thumb gets its own INDEPENDENT channel holding the
    /// SPACE key (' '), so all ten digits can hold simultaneously.
    /// Conflict and episode semantics are identical on both channels.
    /// </summary>
    /// <summary>All ten digits of both hands (rework r7).</summary>
    public enum HandDigit
    {
        LeftThumb = 0, LeftIndex = 1, LeftMiddle = 2, LeftRing = 3, LeftPinky = 4,
        RightThumb = 5, RightIndex = 6, RightMiddle = 7, RightRing = 8, RightPinky = 9,
    }

    public sealed class TenFingerInputArbiter
    {
        /// <summary>Why a press/release request was refused. Typed, never a string.</summary>
        public enum RefusalReason
        {
            None = 0,
            FingerNotPartOfLayout = 1,
            UnknownKey = 2,
            FingerAlreadyHolding = 3,
            KeyHeldByOtherFinger = 4,
            ReleaseWithoutHold = 5,
            StaleEpisode = 6,
            InvalidTerminalTime = 7,
        }

        /// <summary>An active hold: one episode of one finger on one key.</summary>
        public struct Hold
        {
            public long EpisodeId;
            public KeyboardLab.Finger Finger;
            public char Key;
            public double AcquiredTimeSeconds;
            public Vector3 ProbePositionMeters;
        }

        /// <summary>Typed request outcome — one request, one outcome, no partial state.</summary>
        public struct PressResult
        {
            public bool Granted;
            public RefusalReason Refusal;
            public KeyboardLab.Finger Finger;
            public char Key;
            public long EpisodeId;
            public double TimeSeconds;
        }

        /// <summary>Terminal event with full identity for trace export.</summary>
        public struct TerminalEvent
        {
            public long EpisodeId;
            public KeyboardLab.Finger Finger;
            public char Key;
            public double ReleaseTimeSeconds;
            public bool WasStale;
            /// <summary>r12: the ten-digit channel that held this episode
            /// (letters map their digit; thumbs carry their own digit) —
            /// a bulk-release ledger covers all TEN channels.</summary>
            public HandDigit Digit;
            /// <summary>r12: true when the terminal closes a THUMB (space)
            /// channel — Finger is then meaningless and must not be read.</summary>
            public bool IsThumb;
        }

        private sealed class Episode
        {
            public long Id;
            public char Key;
            public double AcquiredTimeSeconds;
            public Vector3 ProbePositionMeters;
        }

        private readonly Dictionary<KeyboardLab.Finger, Episode> holds =
            new Dictionary<KeyboardLab.Finger, Episode>();

        private long nextEpisodeId;
        private int grantedCount;
        // Rework r7: independent per-thumb channels (space key). Keyed by
        // HandDigit so LeftThumb and RightThumb hold simultaneously.
        private readonly Dictionary<HandDigit, Episode> thumbHolds =
            new Dictionary<HandDigit, Episode>();
        /// <summary>The key the thumb channels hold (independent of A-Z).</summary>
        public const char ThumbKey = ' ';
        private int refusedCount;
        private int staleReleaseCount;
        private int releasedCount;

        public int GrantedCount { get { return grantedCount; } }

        public int RefusedCount { get { return refusedCount; } }

        public int StaleReleaseCount { get { return staleReleaseCount; } }

        public int ReleasedCount { get { return releasedCount; } }

        public int ActiveHoldCount { get { return holds.Count + thumbHolds.Count; } }

        /// <summary>Snapshot of the current holds with full episode identity.</summary>
        public Hold[] HoldSnapshot()
        {
            var snapshot = new Hold[holds.Count];
            int i = 0;
            foreach (var kv in holds)
            {
                snapshot[i++] = new Hold
                {
                    EpisodeId = kv.Value.Id,
                    Finger = kv.Key,
                    Key = kv.Value.Key,
                    AcquiredTimeSeconds = kv.Value.AcquiredTimeSeconds,
                    ProbePositionMeters = kv.Value.ProbePositionMeters,
                };
            }
            return snapshot;
        }

        /// <summary>
        /// Requests a press. <paramref name="timeSeconds"/> is the caller's
        /// monotonic event time (injected, never self-read) recorded on the
        /// episode for terminal-identity checks.
        /// </summary>
        public PressResult Press(KeyboardLab.Finger finger, char key, Vector3 probePositionMeters, double timeSeconds)
        {
            var result = new PressResult { Finger = finger, Key = char.ToUpperInvariant(key), TimeSeconds = timeSeconds };

            if (finger < KeyboardLab.Finger.LeftPinky || finger > KeyboardLab.Finger.RightPinky)
            {
                result.Refusal = RefusalReason.FingerNotPartOfLayout;
                refusedCount++;
                return result;
            }
            if (double.IsNaN(timeSeconds) || double.IsInfinity(timeSeconds))
            {
                result.Refusal = RefusalReason.UnknownKey;
                refusedCount++;
                return result;
            }
            bool knownKey = false;
            foreach (var letter in KeyboardLab.ExpectedLetters)
            {
                if (letter == result.Key)
                {
                    knownKey = true;
                    break;
                }
            }
            if (!knownKey)
            {
                result.Refusal = RefusalReason.UnknownKey;
                refusedCount++;
                return result;
            }
            if (holds.ContainsKey(finger))
            {
                result.Refusal = RefusalReason.FingerAlreadyHolding;
                refusedCount++;
                return result;
            }
            foreach (var kv in holds)
            {
                if (kv.Value.Key == result.Key)
                {
                    result.Refusal = RefusalReason.KeyHeldByOtherFinger;
                    refusedCount++;
                    return result;
                }
            }

            nextEpisodeId++;
            holds[finger] = new Episode
            {
                Id = nextEpisodeId,
                Key = result.Key,
                AcquiredTimeSeconds = timeSeconds,
                ProbePositionMeters = probePositionMeters,
            };
            grantedCount++;
            result.Granted = true;
            result.EpisodeId = nextEpisodeId;
            result.TimeSeconds = timeSeconds;
            return result;
        }

        /// <summary>
        /// Rework r7: presses with a DIGIT (all ten). Letter digits route to
        /// the inherited 8-finger letter channels; a thumb digit opens an
        /// INDEPENDENT thumb channel holding the SPACE key. Episode,
        /// conflict and time semantics are identical on both channels.
        /// </summary>
        public PressResult PressDigit(HandDigit digit, Vector3 probePositionMeters, double timeSeconds)
        {
            var result = new PressResult
            {
                Finger = KeyboardLab.Finger.LeftPinky, // placeholder; thumbs hold no letter
                Key = ThumbKey,
                TimeSeconds = timeSeconds,
            };

            if (digit == HandDigit.LeftThumb || digit == HandDigit.RightThumb)
            {
                if (double.IsNaN(timeSeconds) || double.IsInfinity(timeSeconds))
                {
                    result.Refusal = RefusalReason.InvalidTerminalTime;
                    refusedCount++;
                    return result;
                }
                if (thumbHolds.ContainsKey(digit))
                {
                    result.Refusal = RefusalReason.FingerAlreadyHolding;
                    refusedCount++;
                    return result;
                }
                nextEpisodeId++;
                thumbHolds[digit] = new Episode
                {
                    Id = nextEpisodeId,
                    Key = ThumbKey,
                    AcquiredTimeSeconds = timeSeconds,
                    ProbePositionMeters = probePositionMeters,
                };
                grantedCount++;
                result.Granted = true;
                result.EpisodeId = nextEpisodeId;
                return result;
            }

            KeyboardLab.Finger letterFinger = DigitToLetterFinger(digit);
            return Press(letterFinger, DigitToDeclaredKey(digit), probePositionMeters, timeSeconds);
        }

        /// <summary>
        /// Rework r7: releases a digit's hold by episode identity. Thumb
        /// channels release from the thumb map; letter digits fall through
        /// to the episode-identified letter release.
        /// </summary>
        public bool ReleaseDigit(HandDigit digit, long episodeId, double timeSeconds,
            out char releasedKey, out RefusalReason refusal)
        {
            releasedKey = default;
            refusal = RefusalReason.None;
            if (digit == HandDigit.LeftThumb || digit == HandDigit.RightThumb)
            {
                Episode ep;
                if (!thumbHolds.TryGetValue(digit, out ep) || ep.Id != episodeId)
                {
                    staleReleaseCount++;
                    refusal = RefusalReason.StaleEpisode;
                    return false;
                }
                if (double.IsNaN(timeSeconds) || double.IsInfinity(timeSeconds))
                {
                    refusal = RefusalReason.InvalidTerminalTime;
                    return false;
                }
                // r11 (hb-20261202-1613): a terminal that PRE-DATES its
                // acquisition is causally impossible — it must not consume
                // the hold, same rule the letter path enforces. The review's
                // probe (Down at 1.0, Up at 0.9) found this missing.
                if (timeSeconds < ep.AcquiredTimeSeconds)
                {
                    refusal = RefusalReason.InvalidTerminalTime;
                    return false;
                }
                thumbHolds.Remove(digit);
                releasedKey = ep.Key;
                releasedCount++;
                releasedThumbProbes[episodeId] = ep.ProbePositionMeters;
                releasedThumbChannels[episodeId] = (int)digit;
                // r10: the released thumb keeps its KEY identity so a short
                // press (Down then Up both before the batch drain) still
                // resolves through TryGetEpisodeKey when the grant is finally
                // consumed — without this, the space press is silently lost.
                releasedEpisodeKeys[episodeId] = ep.Key;
                // r9: THUMB release forwards the Up through the dedicated
                // thumb channel (independent ids end to end — no Index
                // aliasing), mirroring arbiter truth at the ingress.
                if (_bridgeIngress != null && typedEpisodes.Contains(episodeId))
                {
                    _bridgeIngress.HandleThumbUp(episodeId, (int)digit);
                }
                return true;
            }
            return Release(DigitToLetterFinger(digit), episodeId, timeSeconds,
                out releasedKey, out refusal);
        }

        /// <summary>Rework r7: is the given thumb channel currently holding?</summary>
        public bool IsThumbHeld(HandDigit digit)
        {
            return thumbHolds.ContainsKey(digit);
        }

        /// <summary>Rework r7: the live thumb episode id, or 0 when idle.</summary>
        public long ThumbEpisode(HandDigit digit)
        {
            Episode ep;
            return thumbHolds.TryGetValue(digit, out ep) ? ep.Id : 0;
        }

        /// <summary>Maps a non-thumb digit to its letter-channel finger.</summary>
        private static KeyboardLab.Finger DigitToLetterFinger(HandDigit digit)
        {
            switch (digit)
            {
                case HandDigit.LeftIndex: return KeyboardLab.Finger.LeftIndex;
                case HandDigit.LeftMiddle: return KeyboardLab.Finger.LeftMiddle;
                case HandDigit.LeftRing: return KeyboardLab.Finger.LeftRing;
                case HandDigit.LeftPinky: return KeyboardLab.Finger.LeftPinky;
                case HandDigit.RightIndex: return KeyboardLab.Finger.RightIndex;
                case HandDigit.RightMiddle: return KeyboardLab.Finger.RightMiddle;
                case HandDigit.RightRing: return KeyboardLab.Finger.RightRing;
                case HandDigit.RightPinky: return KeyboardLab.Finger.RightPinky;
                default: return KeyboardLab.Finger.LeftPinky;
            }
        }

        /// <summary>The letter a non-thumb digit declares (its home-key anchor).</summary>
        /// <summary>r12: the ten-digit channel of a letter finger.</summary>
        internal static HandDigit LetterFingerToDigit(KeyboardLab.Finger finger)
        {
            switch (finger)
            {
                case KeyboardLab.Finger.LeftIndex: return HandDigit.LeftIndex;
                case KeyboardLab.Finger.LeftMiddle: return HandDigit.LeftMiddle;
                case KeyboardLab.Finger.LeftRing: return HandDigit.LeftRing;
                case KeyboardLab.Finger.LeftPinky: return HandDigit.LeftPinky;
                case KeyboardLab.Finger.RightIndex: return HandDigit.RightIndex;
                case KeyboardLab.Finger.RightMiddle: return HandDigit.RightMiddle;
                case KeyboardLab.Finger.RightRing: return HandDigit.RightRing;
                case KeyboardLab.Finger.RightPinky: return HandDigit.RightPinky;
                default: return HandDigit.LeftThumb;
            }
        }

        private static char DigitToDeclaredKey(HandDigit digit)
        {
            switch (digit)
            {
                case HandDigit.LeftIndex: return 'F';
                case HandDigit.LeftMiddle: return 'D';
                case HandDigit.LeftRing: return 'S';
                case HandDigit.LeftPinky: return 'A';
                case HandDigit.RightIndex: return 'J';
                case HandDigit.RightMiddle: return 'K';
                case HandDigit.RightRing: return 'L';
                case HandDigit.RightPinky: return 'P'; // the only right-pinky letter in the A-Z layout
                default: return 'A';
            }
        }

        /// <summary>
        /// Releases a hold BY EPISODE IDENTITY. A release whose episode id no
        /// longer matches the finger's current hold (re-acquired after a lost
        /// terminal) is a counted STALE refusal that leaves the new hold
        /// untouched — the core r1 fix.
        /// </summary>
        public bool Release(KeyboardLab.Finger finger, long episodeId, double timeSeconds,
            out char releasedKey, out RefusalReason refusal)
        {
            releasedKey = default;
            refusal = RefusalReason.None;

            if (double.IsNaN(timeSeconds) || double.IsInfinity(timeSeconds))
            {
                // A terminal without a valid monotonic time is not consumable.
                refusal = RefusalReason.InvalidTerminalTime;
                refusedCount++;
                return false;
            }

            Episode episode;
            if (!holds.TryGetValue(finger, out episode))
            {
                refusal = RefusalReason.ReleaseWithoutHold;
                staleReleaseCount++;
                return false;
            }
            if (timeSeconds < episode.AcquiredTimeSeconds)
            {
                // Terminal pre-dates acquisition: causally impossible, never
                // consume it (it cannot terminate a hold it precedes).
                // r6: InvalidTerminalTime counts in the REFUSED denominator —
                // one refusal reason must not land in two denominators (NaN
                // and pre-dating terminals are both malformed requests).
                refusal = RefusalReason.InvalidTerminalTime;
                refusedCount++;
                return false;
            }
            if (episode.Id != episodeId)
            {
                // Stale terminal: the named episode is gone (already released
                // or superseded by a re-acquired hold). The CURRENT hold must
                // survive this late duplicate.
                refusal = RefusalReason.StaleEpisode;
                staleReleaseCount++;
                return false;
            }

            releasedKey = episode.Key;
            releasedEpisodeKeys[episode.Id] = episode.Key;
            releasedEpisodeProbes[episode.Id] = episode.ProbePositionMeters;
            releasedEpisodeFingers[episode.Id] = finger;
            holds.Remove(finger);
            releasedCount++;
            // r6: forward the Up through the bridge for TYPED episodes —
            // the ingress live-state must mirror arbiter truth, or the next
            // press on the same finger is transactionally blackholed.
            // Never forwarded for un-typed episodes (their Down never
            // reached the ingress). Aborted episodes (AbortAll) forward
            // nothing — they die unrecorded by design.
            if (_bridgeIngress != null && typedEpisodes.Contains(episode.Id))
            {
                _bridgeIngress.HandleContactUp(episode.Id, finger);
            }
            return true;
        }

        /// <summary>Convenience overload: release without episode identity (no episode = stale path).</summary>
        public bool Release(KeyboardLab.Finger finger, double timeSeconds, out char releasedKey, out RefusalReason refusal)
        {
            return Release(finger, long.MinValue, timeSeconds, out releasedKey, out refusal);
        }

        /// <summary>
        /// Releases every held key; returns the released episodes. A
        /// non-finite time aborts NOTHING (returns null) — an invalid
        /// terminal time can never bulk-clear holds. Use
        /// <see cref="AbortAll"/> to explicitly discard holds without
        /// consuming their terminals.
        /// </summary>
        public List<TerminalEvent> ReleaseAll(double timeSeconds)
        {
            if (double.IsNaN(timeSeconds) || double.IsInfinity(timeSeconds))
            {
                return null;
            }
            // r12 (hb-20261202-1814): causality is UNIFORM with the single
            // Release — a bulk terminal that pre-dates ANY hold's
            // acquisition is a typed InvalidTerminalTime refusal of the
            // WHOLE call (nothing consumed, nothing cleared). A bulk
            // release can never close an episode it precedes.
            foreach (var kv in holds)
            {
                if (timeSeconds < kv.Value.AcquiredTimeSeconds)
                {
                    refusedCount++;
                    return null;
                }
            }
            foreach (var kv in thumbHolds)
            {
                if (timeSeconds < kv.Value.AcquiredTimeSeconds)
                {
                    refusedCount++;
                    return null;
                }
            }

            var terminals = new List<TerminalEvent>(holds.Count + thumbHolds.Count);
            foreach (var kv in holds)
            {
                terminals.Add(new TerminalEvent
                {
                    EpisodeId = kv.Value.Id,
                    Finger = kv.Key,
                    Key = kv.Value.Key,
                    ReleaseTimeSeconds = timeSeconds,
                    WasStale = false,
                    Digit = LetterFingerToDigit(kv.Key),
                });
                // r6: forward the Up for typed episodes (see BindIngress).
                if (_bridgeIngress != null && typedEpisodes.Contains(kv.Value.Id))
                {
                    _bridgeIngress.HandleContactUp(kv.Value.Id, kv.Key);
                }
                releasedEpisodeKeys[kv.Value.Id] = kv.Value.Key;
                releasedEpisodeProbes[kv.Value.Id] = kv.Value.ProbePositionMeters;
                releasedEpisodeFingers[kv.Value.Id] = kv.Key;
                releasedCount++;
            }
            holds.Clear();
            // r11 (hb-20261202-1613): a typed thumb must not survive a
            // ReleaseAll either — terminate every thumb hold with its
            // forwarded Up so no live space stays at the ingress.
            foreach (var kv in thumbHolds)
            {
                if (_bridgeIngress != null && typedEpisodes.Contains(kv.Value.Id))
                {
                    _bridgeIngress.HandleThumbUp(kv.Value.Id, (int)kv.Key);
                }
                releasedThumbProbes[kv.Value.Id] = kv.Value.ProbePositionMeters;
                releasedThumbChannels[kv.Value.Id] = (int)kv.Key;
                releasedEpisodeKeys[kv.Value.Id] = kv.Value.Key;
                // r12: thumb terminals join the RETURNED ledger — a bulk
                // release reports all TEN channels, not just the letters.
                terminals.Add(new TerminalEvent
                {
                    EpisodeId = kv.Value.Id,
                    // thumbs live outside the letter enum: Finger stays default
                    Key = kv.Value.Key,
                    ReleaseTimeSeconds = timeSeconds,
                    WasStale = false,
                    Digit = kv.Key,
                    IsThumb = true,
                });
                releasedCount++;
            }
            thumbHolds.Clear();
            return terminals;
        }

        /// <summary>
        /// Explicit ABORT: discards every hold WITHOUT consuming terminals
        /// (no release events are produced — episodes die unrecorded).
        /// Distinct from <see cref="ReleaseAll"/>, which consumes valid
        /// release terminals per hold.
        /// </summary>
        public int AbortAll()
        {
            int count = holds.Count + thumbHolds.Count;
            // r11: a TYPED thumb episode is live at the ingress — aborting
            // it must close that live state or the space stays held forever
            // (the review's C# probe found exactly this leak).
            foreach (var kv in thumbHolds)
            {
                if (_bridgeIngress != null && typedEpisodes.Contains(kv.Value.Id))
                {
                    _bridgeIngress.HandleThumbUp(kv.Value.Id, (int)kv.Key);
                }
            }
            // r12 (hb-20261202-1814): the same leak for LETTERS — a typed
            // letter hold is live at the ingress too; aborting must close
            // ALL TEN channels uniformly (thumb + letter), or a stale
            // letter key stays held at the ingress forever.
            foreach (var kv in holds)
            {
                if (_bridgeIngress != null && typedEpisodes.Contains(kv.Value.Id))
                {
                    _bridgeIngress.HandleContactUp(kv.Value.Id, kv.Key);
                }
            }
            thumbHolds.Clear();
            holds.Clear();
            return count;
        }

        /// <summary>
        /// Bridges granted presses into a <see cref="KeyboardContactIngress"/>
        /// (the real scene caller) by EPISODE REFERENCE: the arbiter
        /// re-resolves each episode id against its own episode table and
        /// re-feeds the episode's recorded board-local probe position as a
        /// typed, authorized contact DOWN. Caller-constructed results, replayed
        /// ids (idempotent) and fabricated ids (nothing to resolve) type
        /// nothing. Each episode types at most once.
        /// </summary>
        public int TypeGrantedPresses(IEnumerable<long> episodeIds, KeyboardContactIngress ingress)
        {
            if (ingress == null)
            {
                throw new ArgumentNullException(nameof(ingress));
            }
            int typedBefore = ingress.ConfirmedCount;
            foreach (long episodeId in episodeIds)
            {
                if (typedEpisodes.Contains(episodeId))
                {
                    continue; // replayed grant: idempotent, never double-typed
                }
                Vector3 probePosition;
                if (!TryGetEpisodeProbe(episodeId, out probePosition))
                {
                    continue; // unknown/fabricated episode: nothing to type
                }
                char key;
                if (!TryGetEpisodeKey(episodeId, out key))
                {
                    continue; // unknown/fabricated episode: nothing to type
                }
                // r6 (kimi-k3 review): COMMIT AFTER ACCEPTANCE, never before.
                // The episode is marked typed only when the ingress actually
                // admitted the Down; a transactionally refused Down (finger
                // busy) leaves the episode un-typed, so the retry path stays
                // open instead of being blackholed as "already replayed".
                // r9: THUMB episodes take the dedicated thumb channel route
                // (independent live-episode keys — no letter-finger alias).
                if (TryGetThumbChannel(episodeId, out var channel))
                {
                    if (ingress.HandleThumbDown(episodeId, channel, key, probePosition))
                    {
                        typedEpisodes.Add(episodeId);
                        // r10: atomic ordered Down/terminal replay — an
                        // episode the arbiter already closed (short press:
                        // Up consumed before this drain) must not leave a
                        // terminal-less live key at the ingress. The Up is
                        // delivered immediately after its accepted Down.
                        if (!EpisodeIsLive(episodeId))
                        {
                            ingress.HandleThumbUp(episodeId, channel);
                        }
                    }
                    continue;
                }
                if (ingress.HandleContactDown(episodeId, fingerOfEpisode(episodeId), key, probePosition))
                {
                    typedEpisodes.Add(episodeId);
                    // r10: same atomic Down/terminal pairing for the letter
                    // path — replaying a released letter episode yields a
                    // complete Down→Up pair, never a stuck live key.
                    if (!EpisodeIsLive(episodeId))
                    {
                        ingress.HandleContactUp(episodeId, fingerOfEpisode(episodeId));
                    }
                }
            }
            return ingress.ConfirmedCount - typedBefore;
        }

        /// <summary>r9: resolves the thumb channel for a thumb episode id.</summary>
        private bool TryGetThumbChannel(long episodeId, out int channel)
        {
            foreach (var kv in thumbHolds)
            {
                if (kv.Value.Id == episodeId)
                {
                    channel = (int)kv.Key;
                    return true;
                }
            }
            return releasedThumbChannels.TryGetValue(episodeId, out channel);
        }

        /// <summary>
        /// r10: is the episode still open at the arbiter (a hold whose id
        /// matches)? Closed episodes replayed through TypeGrantedPresses get
        /// their terminal forwarded atomically after the Down.
        /// </summary>
        private bool EpisodeIsLive(long episodeId)
        {
            foreach (var kv in thumbHolds)
                if (kv.Value.Id == episodeId) return true;
            foreach (var kv in holds)
                if (kv.Value.Id == episodeId) return true;
            return false;
        }

        private readonly Dictionary<long, int> releasedThumbChannels =
            new Dictionary<long, int>();

        private KeyboardLab.Finger fingerOfEpisode(long episodeId)
        {
            foreach (var kv in holds)
            {
                if (kv.Value.Id == episodeId)
                {
                    return kv.Key;
                }
            }
            // r8: thumb episodes carry the HAND's identity through the
            // ingress (the ingress keys live episodes per letter finger).
            foreach (var kv in thumbHolds)
            {
                if (kv.Value.Id == episodeId)
                {
                    return kv.Key == HandDigit.LeftThumb
                        ? KeyboardLab.Finger.LeftIndex
                        : KeyboardLab.Finger.RightIndex;
                }
            }
            KeyboardLab.Finger finger;
            if (releasedEpisodeFingers.TryGetValue(episodeId, out finger))
            {
                return finger;
            }
            return KeyboardLab.Finger.LeftPinky; // unreachable for validated ids
        }

        private readonly Dictionary<long, KeyboardLab.Finger> releasedEpisodeFingers =
            new Dictionary<long, KeyboardLab.Finger>();

        private readonly Dictionary<long, Vector3> episodeProbePositions = new Dictionary<long, Vector3>();

        private bool TryGetEpisodeProbe(long episodeId, out Vector3 probePosition)
        {
            probePosition = Vector3.zero;
            foreach (var kv in holds)
            {
                if (kv.Value.Id == episodeId)
                {
                    probePosition = kv.Value.ProbePositionMeters;
                    return true;
                }
            }
            // r8: THUMB channels are first-class episodes — the resolver must
            // find them or TypeGrantedPresses silently skips a granted space.
            foreach (var kv in thumbHolds)
            {
                if (kv.Value.Id == episodeId)
                {
                    probePosition = kv.Value.ProbePositionMeters;
                    return true;
                }
            }
            if (releasedThumbProbes.TryGetValue(episodeId, out probePosition))
                return true;
            return releasedEpisodeProbes.TryGetValue(episodeId, out probePosition);
        }

        private readonly Dictionary<long, Vector3> releasedThumbProbes =
            new Dictionary<long, Vector3>();

        private readonly Dictionary<long, Vector3> releasedEpisodeProbes = new Dictionary<long, Vector3>();

        private readonly HashSet<long> typedEpisodes = new HashSet<long>();

        private bool TryGetEpisodeKey(long episodeId, out char key)
        {
            foreach (var kv in holds)
            {
                if (kv.Value.Id == episodeId)
                {
                    key = kv.Value.Key;
                    return true;
                }
            }
            // r8: thumb channels resolve to their held key (space).
            foreach (var kv in thumbHolds)
            {
                if (kv.Value.Id == episodeId)
                {
                    key = kv.Value.Key;
                    return true;
                }
            }
            // Released episodes keep their identity for the bridge.
            return releasedEpisodeKeys.TryGetValue(episodeId, out key);
        }

        private readonly Dictionary<long, char> releasedEpisodeKeys = new Dictionary<long, char>();

        private KeyboardContactIngress _bridgeIngress;

        /// <summary>
        /// r6: binds the bridge's UP counterpart. While bound, every TYPED
        /// episode the arbiter releases (Release / ReleaseAll) forwards its
        /// Up to this ingress, so the ingress never keeps a finger busy for
        /// an episode that has already ended in arbiter truth. Pass null to
        /// unbind. Un-typed and aborted episodes forward nothing.
        /// </summary>
        public void BindIngress(KeyboardContactIngress ingress)
        {
            _bridgeIngress = ingress;
        }
    }
}
