using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-106: true ten-independent-fingertip keyboard ingress. Every
    /// fingertip of both hands is an INDEPENDENT contact actor with its own
    /// <see cref="FingertipIdentity"/> on the virtual keyboard — this
    /// replaces the whole-hand-root representation and the fixed
    /// index-finger mapping: the buffer channel is derived from the TIP'S
    /// OWN identity (a left-middle tip presses as LeftMiddle even when the
    /// geometry classifies a key whose standard layout finger is another),
    /// and any of the ten tips can hold an episode while any other does.
    ///
    /// Every Down is episode-identified and re-classified through the
    /// frozen canonical seam (<see cref="VirtualKeyboardGeometry"/>) in
    /// board-local metres; letter tips drive their
    /// <see cref="KeyboardLab.Finger"/> channel, thumb tips drive the
    /// SPACE bar through their own channel. Episode semantics mirror the
    /// accepted KeyboardContactIngress: consumed ids are terminal (a
    /// duplicate or cross-tip reuse is a typed refusal), a tip holds at
    /// most one live episode, stale Ups are counted no-ops and every
    /// refusal path is transactional (no state mutation, no counter drift).
    /// </summary>
    public sealed class FingertipKeyboardIngress
    {
        private KeyboardTextBuffer buffer = new KeyboardTextBuffer();

        /// <summary>Live episode id per fingertip actor (dense 0..9 channels).</summary>
        /// <summary>The idle sentinel stored in liveEpisodes for a free tip.</summary>
        public const long IdleEpisodeSentinel = long.MinValue;

        /// <summary>The minimum episode id the ingress accepts (sentinel excluded).</summary>
        public const long MinValidEpisodeId = IdleEpisodeSentinel + 1;

        private readonly long[] liveEpisodes = Fill(IdleEpisodeSentinel);

        /// <summary>
        /// Episode-id validation: the idle sentinel itself can never
        /// become a live episode id (it would make a tip look held while
        /// idle), and non-positive ids are rejected outright.
        /// </summary>
        static bool IsValidEpisodeId(long episodeId)
        {
            return episodeId > 0 && episodeId != IdleEpisodeSentinel;
        }

        /// <summary>Episodes whose Down was consumed through ANY tip.</summary>
        private readonly HashSet<long> consumedEpisodes = new HashSet<long>();

        private int confirmedCount;
        private int duplicateCount;
        private int missedCount;
        private int cancelledCount;
        private int staleUpCount;

        public string Text { get { return buffer.Text; } }

        public int ConfirmedCount { get { return confirmedCount; } }

        public int DuplicateCount { get { return duplicateCount; } }

        public int MissedCount { get { return missedCount; } }

        public int CancelledCount { get { return cancelledCount; } }

        public int StaleUpCount { get { return staleUpCount; } }

        /// <summary>Whether the tip currently holds a live episode.</summary>
        public bool IsHeld(FingertipIdentity tip)
        {
            return liveEpisodes[tip.ChannelId] != IdleEpisodeSentinel;
        }

        /// <summary>The live episode id of a tip (typed out-of-range read).</summary>
        public long LiveEpisodeId(FingertipIdentity tip)
        {
            long id = liveEpisodes[tip.ChannelId];
            if (id == IdleEpisodeSentinel)
                throw new InvalidOperationException("no live episode on " + tip);
            return id;
        }

        /// <summary>
        /// Handles an authorized contact DOWN from one fingertip actor. The
        /// probe is re-classified through the canonical seam in board-local
        /// space; the declared key must agree for letters; thumbs may only
        /// declare SPACE. The episode id makes retries idempotent.
        /// </summary>
        public bool HandleContactDown(long episodeId, FingertipIdentity tip, char declaredKey,
            Vector3 boardLocalPositionMeters)
        {
            if (!IsValidEpisodeId(episodeId))
            {
                cancelledCount++;
                return false; // sentinel or non-positive id: a typed cancel, nothing consumed
            }
            if (consumedEpisodes.Contains(episodeId))
            {
                duplicateCount++;
                return false; // duplicate episode: already consumed exactly once, through ANY tip
            }
            if (IsHeld(tip))
            {
                duplicateCount++; // this tip already holds an active episode of its own
                return false;
            }

            if (tip.IsThumb)
            {
                return HandleThumbDown(episodeId, tip, declaredKey, boardLocalPositionMeters);
            }

            // Letter tip: the canonical seam must classify the probe onto
            // the declared key. Off-board or disagreeing identities are
            // typed losses — nothing is consumed.
            if (declaredKey == ' ')
            {
                missedCount++;
                return false; // a letter fingertip never types the space bar
            }
            if (!VirtualKeyboardGeometry.TryGetCandidate(
                boardLocalPositionMeters.x, boardLocalPositionMeters.y, boardLocalPositionMeters.z,
                out var candidate))
            {
                missedCount++; // off-board contact
                return false;
            }
            if (candidate.Key != char.ToUpperInvariant(declaredKey))
            {
                missedCount++; // probe/declaration disagreement
                return false;
            }

            // Transactional: the buffer's acceptance is the precondition;
            // a refusal must not consume the episode id, flip the live
            // episode or increment the confirmed counter.
            if (!buffer.Down(episodeId, candidate.Key, tip.LetterFinger,
                new Vector3(boardLocalPositionMeters.x, boardLocalPositionMeters.y, boardLocalPositionMeters.z),
                true))
            {
                return false;
            }
            consumedEpisodes.Add(episodeId);
            liveEpisodes[tip.ChannelId] = episodeId;
            confirmedCount++;
            return true;
        }

        /// <summary>
        /// Handles a contact UP. Only the Up carrying the tip's LIVE episode
        /// id releases the hold; stale Ups are counted no-ops that leave the
        /// hold intact.
        /// </summary>
        public bool HandleContactUp(long episodeId, FingertipIdentity tip)
        {
            return HandleContactUp(episodeId, tip, cancelled: false);
        }

        /// <summary>
        /// Handles a contact terminal with an explicit CANCEL path: a scene
        /// source that loses the contact mid-episode (sensor drop, hand
        /// leave, occlusion abort) calls with cancelled=true — the hold is
        /// released WITHOUT typing the terminal and the event is counted
        /// in CancelledCount (the previously dangling counter). A stale or
        /// unknown episode stays a counted no-op in both paths.
        /// </summary>
        public bool HandleContactUp(long episodeId, FingertipIdentity tip, bool cancelled)
        {
            long liveId = liveEpisodes[tip.ChannelId];
            if (liveId == IdleEpisodeSentinel || liveId != episodeId)
            {
                staleUpCount++;
                return false;
            }
            liveEpisodes[tip.ChannelId] = IdleEpisodeSentinel;
            bool released = tip.IsThumb ? buffer.UpThumb(episodeId) : buffer.Up(tip.LetterFinger, episodeId);
            if (cancelled)
            {
                cancelledCount++;
            }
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
            Fill(liveEpisodes, IdleEpisodeSentinel);
            consumedEpisodes.Clear();
            confirmedCount = 0;
            duplicateCount = 0;
            missedCount = 0;
            cancelledCount = 0;
            staleUpCount = 0;
        }

        /// <summary>
        /// Thumb path: the SPACE bar is off the A-Z grid, so the Down is
        /// validated by identity (declared space, fresh episode) and routed
        /// to the buffer's thumb channel keyed by the tip's dense channel id
        /// — a same-side thumb and index never alias to one live slot.
        /// </summary>
        private bool HandleThumbDown(long episodeId, FingertipIdentity tip, char declaredKey,
            Vector3 boardLocalPositionMeters)
        {
            if (declaredKey != ' ')
            {
                missedCount++; // thumbs hold space only
                return false;
            }
            if (buffer.KnowsEpisode(episodeId))
            {
                duplicateCount++; // cross-channel identity theft guard
                return false;
            }
            if (!buffer.DownThumb(episodeId, tip.ChannelId, true))
            {
                return false;
            }
            consumedEpisodes.Add(episodeId);
            liveEpisodes[tip.ChannelId] = episodeId;
            confirmedCount++;
            return true;
        }

        static long[] Fill(long value)
        {
            var array = new long[FingertipIdentity.Count];
            Fill(array, value);
            return array;
        }

        static void Fill(long[] array, long value)
        {
            for (int i = 0; i < array.Length; i++)
            {
                array[i] = value;
            }
        }
    }
}
