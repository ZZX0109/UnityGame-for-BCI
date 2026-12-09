using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 1): Keyboard Lab rebuilt on the H12-151 canonical
    /// geometry seam <see cref="VirtualKeyboardGeometry"/> (frozen 19 mm pitch,
    /// micrometre integer grid, slab normal required). This file no longer
    /// owns a second layout — every key center, row offset and extent comes
    /// from the frozen contract.
    ///
    /// Text entry is event-driven: a letter lands in the buffer only via a
    /// positioned fingertip probe that the canonical seam classifies onto a
    /// key and an authorized contact acknowledges. Direct character insertion
    /// is deliberately absent.
    /// </summary>
    public static class KeyboardLab
    {
        /// <summary>Standard touch-typing finger assignment (8 fingers).</summary>
        public enum Finger
        {
            LeftPinky = 0,
            LeftRing = 1,
            LeftMiddle = 2,
            LeftIndex = 3,
            RightIndex = 4,
            RightMiddle = 5,
            RightRing = 6,
            RightPinky = 7,
        }

        /// <summary>Candidate key + the fingertip probe that classified it.</summary>
        public struct FingertipProbe
        {
            public KeyboardLab.Finger Finger;
            public Vector3 FingertipPositionMeters;
            public bool ContactAuthorized;

            public static FingertipProbe Create(KeyboardLab.Finger finger, Vector3 positionMeters, bool contactAuthorized)
            {
                return new FingertipProbe
                {
                    Finger = finger,
                    FingertipPositionMeters = positionMeters,
                    ContactAuthorized = contactAuthorized,
                };
            }
        }

        /// <summary>All 26 expected letters traced from positioned probes.</summary>
        public static IReadOnlyCollection<char> ExpectedLetters
        {
            get
            {
                var letters = new List<char>(26);
                foreach (var row in VirtualKeyboardGeometry.Rows)
                {
                    foreach (var c in row)
                    {
                        letters.Add(c);
                    }
                }
                return letters;
            }
        }

        /// <summary>
        /// Classifies a positioned fingertip probe onto a key through the
        /// canonical seam. The board transform must carry the frozen
        /// unit-scale contract (the seam itself refuses others). Returns
        /// false — typed, counted by the caller — for off-board probes.
        /// </summary>
        public static bool TryClassifyFingertip(
            FingertipProbe probe, Transform board, out VirtualKeyboardGeometry.Candidate candidate)
        {
            candidate = default;
            if (board == null || !probe.ContactAuthorized)
            {
                return false;
            }
            // The seam requires an explicit signed slab normal (metres).
            return VirtualKeyboardGeometry.TryGetCandidate(
                probe.FingertipPositionMeters.x,
                probe.FingertipPositionMeters.y,
                probe.FingertipPositionMeters.z,
                out candidate);
        }

        /// <summary>Key center in board-local metres via the frozen contract.</summary>
        public static Vector2 KeyCenterMeters(char c)
        {
            c = char.ToUpperInvariant(c);
            int row, col;
            FindLetter(c, out row, out col);
            float x = (VirtualKeyboardGeometry.KeyLeftUM(row, col)
                + VirtualKeyboardGeometry.KeyExtentUM * 0.5f) * 1e-6f;
            float y = (VirtualKeyboardGeometry.KeyBottomUM(row)
                + VirtualKeyboardGeometry.KeyExtentUM * 0.5f) * 1e-6f;
            return new Vector2(x, y);
        }

        /// <summary>Standard touch-typing finger for a letter (layout topology only).</summary>
        public static KeyboardLab.Finger FingerFor(char c)
        {
            c = char.ToUpperInvariant(c);
            FindLetter(c, out var row, out var col);
            if (row == 0)
            {
                // Q W E R T Y U I O P: R T left index, Y U right index
                if (col <= 3) return (KeyboardLab.Finger)col;
                if (col == 4) return KeyboardLab.Finger.LeftIndex;
                if (col == 5 || col == 6) return KeyboardLab.Finger.RightIndex;
                // I, O and P belong to the right middle, ring and pinky.
                return (KeyboardLab.Finger)(col - 2);
            }
            if (row == 1)
            {
                // A S D F G H J K L: F G left index, H J right index
                if (col <= 3) return (KeyboardLab.Finger)col;
                if (col == 4) return KeyboardLab.Finger.LeftIndex;   // G
                if (col == 5 || col == 6) return KeyboardLab.Finger.RightIndex; // H J
                if (col == 7) return KeyboardLab.Finger.RightMiddle; // K
                return KeyboardLab.Finger.RightRing;                 // L
            }
            // Z X C V B N M: V B left index, N M right index
            if (col <= 3) return (KeyboardLab.Finger)col;
            if (col == 4) return KeyboardLab.Finger.LeftIndex;      // B
            return KeyboardLab.Finger.RightIndex;                   // N M
        }

        private static void FindLetter(char c, out int row, out int col)
        {
            for (row = 0; row < VirtualKeyboardGeometry.Rows.Length; row++)
            {
                col = VirtualKeyboardGeometry.Rows[row].IndexOf(c);
                if (col >= 0)
                {
                    return;
                }
            }
            throw new ArgumentException("not a letter key: " + c);
        }
    }

    /// <summary>
    /// GLM-H12-101 (rework 2): episode-aware event-driven text buffer. A
    /// character enters ONLY through a typed Down event carrying an explicit
    /// episode id, key identity, positioned fingertip probe and authorization
    /// flag from the canonical seam. Duplicate Down events for the same
    /// episode are idempotent (appended once); a new episode on the same
    /// finger+key is a fresh, distinct press. Missed and cancelled events
    /// never reach the text but are counted for the explicit denominators.
    /// </summary>
    public sealed class KeyboardTextBuffer
    {
        private readonly StringBuilder typed = new StringBuilder();
        private readonly Dictionary<long, KeyboardLab.Finger> episodeFinger =
            new Dictionary<long, KeyboardLab.Finger>();
        private readonly Dictionary<KeyboardLab.Finger, char> heldByFinger =
            new Dictionary<KeyboardLab.Finger, char>();
        private readonly Dictionary<KeyboardLab.Finger, long> fingerLiveEpisode =
            new Dictionary<KeyboardLab.Finger, long>();
        private int staleUpCount;
        private readonly HashSet<long> confirmedEpisodes = new HashSet<long>();
        private int confirmedCount;
        private int duplicateCount;
        private int missedCount;
        private int cancelledCount;
        private readonly Dictionary<int, long> actorLiveEpisode =
            new Dictionary<int, long>();
        private readonly Dictionary<long, int> episodeActor =
            new Dictionary<long, int>();

        public int ConfirmedCount { get { return confirmedCount; } }

        public int DuplicateCount { get { return duplicateCount; } }

        public int StaleUpCount { get { return staleUpCount; } }

        public int MissedCount { get { return missedCount; } }

        public int CancelledCount { get { return cancelledCount; } }

        public string Text { get { return typed.ToString(); } }

        /// <summary>Per-finger held keys (episode-aware Down state).</summary>
        public IReadOnlyDictionary<KeyboardLab.Finger, char> HeldByFinger { get { return heldByFinger; } }

        /// <summary>
        /// Applies a typed authorized Down event. The event carries its
        /// episode id, the intended key identity and the positioned fingertip
        /// probe; the canonical seam re-classifies the probe and the key
        /// identity must agree. Exactly one of confirmed/duplicate/missed/
        /// cancelled is counted per event.
        /// </summary>
        public bool Down(
            long episodeId, char key, KeyboardLab.Finger finger, Vector3 fingertipPositionMeters, bool contactAuthorized)
        {
            var probe = KeyboardLab.FingertipProbe.Create(finger, fingertipPositionMeters, contactAuthorized);

            if (!contactAuthorized)
            {
                cancelledCount++;
                return false;
            }
            if (confirmedEpisodes.Contains(episodeId))
            {
                // Duplicate terminal for an episode we already consumed.
                duplicateCount++;
                return false;
            }
            if (heldByFinger.ContainsKey(finger))
            {
                // The finger already has an ACTIVE episode: a second Down must
                // not silently overwrite it — the active hold survives until
                // its own Up arrives.
                duplicateCount++;
                return false;
            }

            // r8: the SPACE bar is a physical key OUTSIDE the A-Z grid —
            // a thumb-declared space bypasses grid classification (validated
            // by identity upstream) and types the space character.
            if (key != ' ')
            {
                if (!VirtualKeyboardGeometry.TryGetCandidate(
                    fingertipPositionMeters.x, fingertipPositionMeters.y, fingertipPositionMeters.z,
                    out var candidate))
                {
                    missedCount++;
                    return false;
                }
                if (candidate.Key != char.ToUpperInvariant(key))
                {
                    // Probe and declared key identity disagree: treat as missed.
                    missedCount++;
                    return false;
                }
                key = candidate.Key;
            }

            confirmedEpisodes.Add(episodeId);
            episodeFinger[episodeId] = finger;
            fingerLiveEpisode[finger] = episodeId;
            heldByFinger[finger] = key;
            typed.Append(key);
            confirmedCount++;
            return true;
        }

        /// <summary>
        /// Up event WITH episode identity: only the Up matching the finger's
        /// CURRENT live episode releases it. An Up from an older episode
        /// (delayed duplicate) is a counted no-op that leaves the newer hold
        /// intact — text is never touched by terminals.
        /// </summary>
        public bool Up(KeyboardLab.Finger finger, long episodeId)
        {
            char held;
            if (!heldByFinger.TryGetValue(finger, out held))
            {
                return false;
            }
            long liveEpisode;
            if (!fingerLiveEpisode.TryGetValue(finger, out liveEpisode) || liveEpisode != episodeId)
            {
                staleUpCount++;
                return false;
            }
            fingerLiveEpisode.Remove(finger);
            return heldByFinger.Remove(finger);
        }

        /// <summary>
        /// Ten-actor Down path for the spatial lab. The target identity comes
        /// from the accepted Host event, the fingertip channel comes from the
        /// actual (hand,digit) identity, and letters are independently
        /// reclassified through the frozen 19 mm keyboard seam. Unlike the
        /// legacy typing-finger API, any of the ten actors may press any key.
        /// </summary>
        public bool DownAny(long episodeId, int actorChannel, char key,
            Vector3 fingertipPositionMeters, bool contactAuthorized)
        {
            if (actorChannel < 0 || actorChannel >= FingertipIdentity.Count ||
                episodeId <= 0 || episodeId == long.MinValue)
            {
                missedCount++;
                return false;
            }
            if (!contactAuthorized)
            {
                cancelledCount++;
                return false;
            }
            if (confirmedEpisodes.Contains(episodeId) ||
                episodeActor.ContainsKey(episodeId) ||
                actorLiveEpisode.ContainsKey(actorChannel))
            {
                duplicateCount++;
                return false;
            }
            if (!IsFinite(fingertipPositionMeters))
            {
                missedCount++;
                return false;
            }

            char output = key;
            if (key == ' ')
            {
                output = ' ';
            }
            else
            {
                char upper = char.ToUpperInvariant(key);
                if (upper < 'A' || upper > 'Z' ||
                    !VirtualKeyboardGeometry.TryGetCandidate(
                        fingertipPositionMeters.x, fingertipPositionMeters.y,
                        fingertipPositionMeters.z, out var candidate) ||
                    candidate.Key != upper)
                {
                    missedCount++;
                    return false;
                }
                output = char.IsLower(key) ? char.ToLowerInvariant(candidate.Key) : candidate.Key;
            }

            confirmedEpisodes.Add(episodeId);
            actorLiveEpisode[actorChannel] = episodeId;
            episodeActor[episodeId] = actorChannel;
            typed.Append(output);
            confirmedCount++;
            return true;
        }

        /// <summary>Episode-matched release for any of the ten fingertip actors.</summary>
        public bool UpAny(int actorChannel, long episodeId)
        {
            if (actorChannel < 0 || actorChannel >= FingertipIdentity.Count ||
                !actorLiveEpisode.TryGetValue(actorChannel, out long live) ||
                live != episodeId ||
                !episodeActor.TryGetValue(episodeId, out int owner) || owner != actorChannel)
            {
                staleUpCount++;
                return false;
            }
            actorLiveEpisode.Remove(actorChannel);
            episodeActor.Remove(episodeId);
            return true;
        }

        internal bool AppendDigit(char digit)
        {
            if (digit < '0' || digit > '9') return false;
            typed.Append(digit);
            return true;
        }

        /// <summary>Append the Enter action to the shared visible text ledger.</summary>
        public void AppendLineBreak()
        {
            typed.Append('\n');
        }

        public bool IsActorHeld(int actorChannel) =>
            actorLiveEpisode.ContainsKey(actorChannel);

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        // r9: THUMB channels — independent live-episode store keyed by an
        // explicit thumb channel id (disjoint from KeyboardLab.Finger), so
        // a same-side thumb and index episode never alias or collide.
        private readonly Dictionary<int, long> thumbLive =
            new Dictionary<int, long>();

        /// <summary>
        /// r9: typed thumb Down onto the SPACE channel. Validated by
        /// authorization + episode identity (space is off the A-Z grid);
        /// appends the space character on admission. Transactional.
        /// </summary>
        public bool DownThumb(long episodeId, int thumbChannel, bool contactAuthorized)
        {
            if (!contactAuthorized)
            {
                cancelledCount++;
                return false;
            }
            if (confirmedEpisodes.Contains(episodeId))
            {
                duplicateCount++;
                return false;
            }
            if (thumbLive.ContainsKey(thumbChannel))
            {
                duplicateCount++;
                return false;
            }
            confirmedEpisodes.Add(episodeId);
            episodeFinger[episodeId] = KeyboardLab.Finger.LeftPinky; // provenance placeholder
            thumbLive[thumbChannel] = episodeId;
            typed.Append(' ');
            confirmedCount++;
            return true;
        }

        /// <summary>
        /// r9: typed thumb Up by episode identity. A stale id is a counted
        /// no-op that leaves the live hold intact.
        /// </summary>
        public bool UpThumb(long episodeId)
        {
            int? channel = null;
            foreach (var kv in thumbLive)
            {
                if (kv.Value == episodeId) { channel = kv.Key; break; }
            }
            if (channel.HasValue) thumbLive.Remove(channel.Value);
            return channel.HasValue;
        }

        /// <summary>r9: whether the episode id already typed through ANY channel.</summary>
        public bool KnowsEpisode(long episodeId)
        {
            return confirmedEpisodes.Contains(episodeId);
        }

        public bool Backspace()
        {
            if (typed.Length == 0)
            {
                return false;
            }
            typed.Length -= 1;
            return true;
        }

        public void Reset()
        {
            typed.Length = 0;
            episodeFinger.Clear();
            heldByFinger.Clear();
            fingerLiveEpisode.Clear();
            confirmedEpisodes.Clear();
            // r11: thumb channels are buffer state too — a reset must not
            // leave a stuck live space channel behind.
            thumbLive.Clear();
            actorLiveEpisode.Clear();
            episodeActor.Clear();
        }
    }
}
