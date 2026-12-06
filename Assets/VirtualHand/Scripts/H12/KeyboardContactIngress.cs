using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 4): the real SCENE caller for the keyboard lab.
    ///
    /// A scene contact source (e.g. VirtualKeyboardLabSceneBuilder board +
    /// SetProbe) reports positioned fingertip contacts in BOARD-LOCAL space;
    /// this component owns the episode lifecycle (Down/Up with explicit
    /// episode ids), feeds every authorized contact through the frozen
    /// canonical seam, and drives a KeyboardTextBuffer. Direct character
    /// injection is impossible: the buffer is private and only reachable
    /// through positioned, authorized, episode-identified events.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Keyboard Contact Ingress")]
    [DisallowMultipleComponent]
    public sealed class KeyboardContactIngress : MonoBehaviour
    {
        /// <summary>A typed authorized contact terminal from the scene source.</summary>
        public struct ContactEvent
        {
            public long EpisodeId;
            public KeyboardLab.Finger Finger;
            public char DeclaredKey;
            public Vector3 BoardLocalPositionMeters;
            public double TimeSeconds;
        }

        [Tooltip("Board transform carrying the canonical 19 mm keyboard (unit scale).")]
        public Transform board;

        private KeyboardTextBuffer buffer = new KeyboardTextBuffer();

        /// <summary>Live episode id per finger (the scene source's ids are reused).</summary>
        private readonly Dictionary<KeyboardLab.Finger, long> liveEpisodes =
            new Dictionary<KeyboardLab.Finger, long>();

        /// <summary>Episodes whose Down was consumed (duplicate/loss discriminators).</summary>
        private readonly HashSet<long> consumedEpisodes = new HashSet<long>();

        private int confirmedCount;
        private int duplicateCount;
        private int missedCount;
        private int cancelledCount;
        private int staleUpCount;

        public int ConfirmedCount { get { return confirmedCount; } }

        public int DuplicateCount { get { return duplicateCount; } }

        public int MissedCount { get { return missedCount; } }

        public int CancelledCount { get { return cancelledCount; } }

        public int StaleUpCount { get { return staleUpCount; } }

        public string Text { get { return buffer.Text; } }

        /// <summary>r8: whether the ingress currently holds a live episode for the letter finger (mirror of buffer state).</summary>
        public bool IsHeld(KeyboardLab.Finger finger) { return buffer.HeldByFinger.ContainsKey(finger); }

        /// <summary>
        /// r9: THUMB channels are first-class — a thumb episode is keyed by
        /// an explicit channel id (negative range, disjoint from the letter
        /// finger domain) so a same-side thumb and index press NEVER alias
        /// to one live-episode slot. Down validates identity only (space is
        /// off-grid), then delegates to the buffer's thumb channel.
        /// </summary>
        public bool HandleThumbDown(long episodeId, int thumbChannel, char declaredKey,
            Vector3 boardLocalPositionMeters)
        {
            if (declaredKey != ' ')
            {
                missedCount++; // thumbs hold space only
                return false;
            }
            if (consumedEpisodes.Contains(episodeId))
            {
                duplicateCount++;
                return false;
            }
            // r9: cross-channel identity theft guard — an episode id that
            // already typed through the LETTER path may never re-enter via
            // the thumb channel (and vice versa: HandleContactDown checks
            // consumedEpisodes symmetrically).
            if (buffer.KnowsEpisode(episodeId))
            {
                duplicateCount++;
                return false;
            }
            if (!buffer.DownThumb(episodeId, thumbChannel, true))
            {
                return false;
            }
            consumedEpisodes.Add(episodeId);
            thumbLive[thumbChannel] = episodeId;
            confirmedCount++;
            return true;
        }

        /// <summary>r9: thumb Up by channel + episode identity.</summary>
        public bool HandleThumbUp(long episodeId, int thumbChannel)
        {
            long live;
            if (!thumbLive.TryGetValue(thumbChannel, out live) || live != episodeId)
            {
                staleUpCount++;
                return false;
            }
            thumbLive.Remove(thumbChannel);
            return buffer.UpThumb(episodeId);
        }

        private readonly Dictionary<int, long> thumbLive = new Dictionary<int, long>();

        /// <summary>r9: whether the thumb channel currently holds a live episode.</summary>
        public bool IsThumbHeld(int thumbChannel) { return thumbLive.ContainsKey(thumbChannel); }

        /// <summary>r12 (GLM-H12-102): audit mirror — how many thumb
        /// channels are live (0..2). Bulk teardown proofs use the count,
        /// not per-channel probes.</summary>
        public int ThumbLiveCount { get { return thumbLive.Count; } }

        public IReadOnlyDictionary<KeyboardLab.Finger, char> HeldByFinger { get { return buffer.HeldByFinger; } }

        /// <summary>
        /// Handles an authorized contact DOWN from the scene source. The probe
        /// is re-classified through the canonical seam in board-local space;
        /// the declared key must agree; the episode id makes retries
        /// idempotent.
        /// </summary>
        public bool HandleContactDown(long episodeId, KeyboardLab.Finger finger, char declaredKey,
            Vector3 boardLocalPositionMeters)
        {
            if (consumedEpisodes.Contains(episodeId))
            {
                duplicateCount++;
                return false; // duplicate episode: already consumed exactly once
            }

            // r8: the SPACE bar is a physical key OUTSIDE the A-Z grid —
            // the canonical seam classifies letters only. A thumb-declared
            // space is validated by identity (declared space, authorized
            // episode) instead of grid classification; anything else still
            // requires the canonical seam to agree.
            if (declaredKey == ' ')
            {
                if (!buffer.Down(episodeId, ' ', finger,
                    new Vector3(boardLocalPositionMeters.x, boardLocalPositionMeters.y, boardLocalPositionMeters.z),
                    true))
                {
                    return false;
                }
                consumedEpisodes.Add(episodeId);
                liveEpisodes[finger] = episodeId;
                confirmedCount++;
                return true;
            }
            if (!VirtualKeyboardGeometry.TryGetCandidate(
                boardLocalPositionMeters.x, boardLocalPositionMeters.y, boardLocalPositionMeters.z,
                out var candidate))
            {
                missedCount++; // off-board contact: typed loss discriminator
                return false;
            }
            if (candidate.Key != char.ToUpperInvariant(declaredKey))
            {
                missedCount++; // probe/declaration disagreement
                return false;
            }

            // TRANSACTIONAL: the buffer's acceptance is the precondition.
            // A refused Down (finger busy with an active episode) must not
            // consume the episode id, flip the live episode or increment the
            // confirmed counter — the whole call is a typed no-op.
            if (!buffer.Down(episodeId, candidate.Key, finger,
                new Vector3(boardLocalPositionMeters.x, boardLocalPositionMeters.y, boardLocalPositionMeters.z),
                true))
            {
                return false;
            }
            consumedEpisodes.Add(episodeId);
            liveEpisodes[finger] = episodeId;
            confirmedCount++;
            return true;
        }

        /// <summary>
        /// Handles a contact UP. Only the Up carrying the finger's LIVE
        /// episode id releases the hold; stale Ups are counted no-ops.
        /// </summary>
        public bool HandleContactUp(long episodeId, KeyboardLab.Finger finger)
        {
            long liveId;
            if (!liveEpisodes.TryGetValue(finger, out liveId) || liveId != episodeId)
            {
                staleUpCount++;
                return false;
            }
            liveEpisodes.Remove(finger);
            return buffer.Up(finger, episodeId);
        }

        /// <summary>Typed diagnostic counters for the machine-readable receipt.</summary>
        public void Counters(out int confirmed, out int duplicate, out int missed, out int cancelled, out int staleUp)
        {
            confirmed = confirmedCount;
            duplicate = duplicateCount;
            missed = missedCount;
            cancelled = cancelledCount;
            staleUp = staleUpCount;
        }

        /// <summary>Clears text and episode state (a new calibration session).</summary>
        public void ResetSession()
        {
            buffer.Reset();
            liveEpisodes.Clear();
            consumedEpisodes.Clear();
            // r11 (hb-20261202-1613): the thumb live-state must reset with
            // everything else, or a thumb held before the reset survives
            // as a stuck space channel.
            thumbLive.Clear();
            confirmedCount = 0;
            duplicateCount = 0;
            missedCount = 0;
            cancelledCount = 0;
            staleUpCount = 0;
        }
    }
}
