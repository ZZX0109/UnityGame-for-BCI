using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 6): the real SCENE caller for the keyboard lab.
    ///
    /// A scene contact source (the KeyboardLabSceneDriver component that
    /// ships IN VirtualKeyboardLab.unity, building board + probe points)
    /// reports positioned fingertip contacts in BOARD-LOCAL space; this
    /// component owns the episode lifecycle (Down/Up with explicit episode
    /// ids), feeds every authorized contact through the frozen canonical
    /// seam, and drives a KeyboardTextBuffer. Direct character injection is
    /// impossible: the buffer is private and only reachable through
    /// positioned, authorized, episode-identified events.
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

        /// <summary>
        /// GLM-H17-114 r4 (review hour07): handles a CANCELLED contact
        /// terminal as its own path — a terminal the system closes itself
        /// (tracking loss, epoch change, host reclaiming the contact).
        /// Distinct from a normal Up: only the live episode's Cancel
        /// releases the hold, and the ingress's cancelledCount is
        /// incremented (Up never touches it), so receipts can prove the
        /// two terminals were routed differently.
        /// </summary>
        public bool HandleContactCancel(long episodeId, KeyboardLab.Finger finger)
        {
            long liveId;
            if (!liveEpisodes.TryGetValue(finger, out liveId) || liveId != episodeId)
            {
                staleUpCount++;
                return false;
            }
            liveEpisodes.Remove(finger);
            bool released = buffer.Cancel(finger, episodeId);
            if (released) cancelledCount++;
            return released;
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
            confirmedCount = 0;
            duplicateCount = 0;
            missedCount = 0;
            cancelledCount = 0;
            staleUpCount = 0;
        }
    }
}
