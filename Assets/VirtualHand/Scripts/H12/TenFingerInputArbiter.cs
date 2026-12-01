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
    /// </summary>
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
        private int refusedCount;
        private int staleReleaseCount;
        private int releasedCount;

        public int GrantedCount { get { return grantedCount; } }

        public int RefusedCount { get { return refusedCount; } }

        public int StaleReleaseCount { get { return staleReleaseCount; } }

        public int ReleasedCount { get { return releasedCount; } }

        public int ActiveHoldCount { get { return holds.Count; } }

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
                refusal = RefusalReason.InvalidTerminalTime;
                staleReleaseCount++;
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
            var terminals = new List<TerminalEvent>(holds.Count);
            foreach (var kv in holds)
            {
                terminals.Add(new TerminalEvent
                {
                    EpisodeId = kv.Value.Id,
                    Finger = kv.Key,
                    Key = kv.Value.Key,
                    ReleaseTimeSeconds = timeSeconds,
                    WasStale = false,
                });
            }
            holds.Clear();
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
            int count = holds.Count;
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
                typedEpisodes.Add(episodeId);
                // Route through the real scene caller's typed contact path:
                // the canonical seam re-classifies the positioned probe.
                ingress.HandleContactDown(episodeId, fingerOfEpisode(episodeId), key, probePosition);
            }
            return ingress.ConfirmedCount - typedBefore;
        }

        private KeyboardLab.Finger fingerOfEpisode(long episodeId)
        {
            foreach (var kv in holds)
            {
                if (kv.Value.Id == episodeId)
                {
                    return kv.Key;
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
            return releasedEpisodeProbes.TryGetValue(episodeId, out probePosition);
        }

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
            // Released episodes keep their identity for the bridge.
            return releasedEpisodeKeys.TryGetValue(episodeId, out key);
        }

        private readonly Dictionary<long, char> releasedEpisodeKeys = new Dictionary<long, char>();
    }
}
