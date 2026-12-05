// GLM-H12-022: the ONE production event-to-text bridge for the dexterous
// input lab. Ten fingertip identities feed ONE FingertipKeyboardIngress
// (the single consumer over the single KeyboardTextBuffer) — no second
// buffer, no GenericVirtualKeyboardConsumer. The bridge owns only the
// scene-side plumbing: episode ids are minted per physical touch, the
// final text and the per-finger event trace are exposed for the scene UI.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Experiments.DexterousInputLab
{
    /// <summary>One replayable entry in the per-finger event trace.</summary>
    [Serializable]
    public struct FingertipTextEvent
    {
        public long EpisodeId;
        public FingertipIdentity Tip;
        public string Kind;        // Down / Up / Cancel / Duplicate / Missed
        public char Key;           // declared key (space for thumbs)
        public double Timestamp;   // seconds, caller clock
    }

    public sealed class DexterousInputLabBridge : MonoBehaviour
    {
        // THE single authorized consumer (accepted H12-106 seam).
        readonly FingertipKeyboardIngress ingress = new FingertipKeyboardIngress();
        readonly List<FingertipTextEvent> trace = new List<FingertipTextEvent>();
        long nextEpisodeId = 1;

        /// <summary>The single final text output.</summary>
        public string Text => ingress.Text;

        public IReadOnlyList<FingertipTextEvent> Trace => trace;

        /// <summary>Mints the next fresh episode id (monotonic, positive).</summary>
        public long NextEpisodeId() => nextEpisodeId++;

        /// <summary>
        /// Physical touch begins: a fresh episode id is minted internally
        /// when the caller passes <see cref="long.MinValue"/> as a "no id"
        /// marker; explicit ids pass through (tests/replay).
        /// </summary>
        public bool TouchDown(FingertipIdentity tip, char declaredKey,
            Vector3 boardLocalPositionMeters, double timestampSeconds)
        {
            long episodeId = NextEpisodeId();
            bool accepted;
            if (tip.IsThumb && declaredKey == ' ')
                accepted = ingress.HandleContactDown(episodeId, tip,
                    declaredKey, boardLocalPositionMeters);
            else
                accepted = ingress.HandleContactDown(episodeId, tip,
                    declaredKey, boardLocalPositionMeters);
            trace.Add(new FingertipTextEvent
            {
                EpisodeId = episodeId,
                Tip = tip,
                Kind = accepted ? "Down" : "Missed",
                Key = declaredKey,
                Timestamp = timestampSeconds,
            });
            return accepted;
        }

        /// <summary>Physical touch ends (confirmed release).</summary>
        public bool TouchUp(FingertipIdentity tip, double timestampSeconds)
        {
            if (!ingress.IsHeld(tip))
            {
                trace.Add(new FingertipTextEvent
                {
                    EpisodeId = FingertipKeyboardIngress.IdleEpisodeSentinel,
                    Tip = tip,
                    Kind = "StaleUp",
                    Timestamp = timestampSeconds,
                });
                return false; // no live hold: a stale Up, text untouched
            }
            long episodeId = ingress.LiveEpisodeId(tip);
            bool accepted = ingress.HandleContactUp(episodeId, tip);
            trace.Add(new FingertipTextEvent
            {
                EpisodeId = episodeId,
                Tip = tip,
                Kind = accepted ? "Up" : (episodeId == FingertipKeyboardIngress.IdleEpisodeSentinel
                    ? "StaleUp" : "Duplicate"),
                Key = default,
                Timestamp = timestampSeconds,
            });
            return accepted;
        }

        /// <summary>
        /// Cancelled episode (tracking loss / source change): the held key
        /// is released WITHOUT typing a second character.
        /// </summary>
        public bool TouchCancel(FingertipIdentity tip, double timestampSeconds)
        {
            if (!ingress.IsHeld(tip))
                return false; // nothing live to cancel
            long episodeId = ingress.LiveEpisodeId(tip);
            bool accepted = ingress.HandleContactUp(episodeId, tip, true);
            trace.Add(new FingertipTextEvent
            {
                EpisodeId = episodeId,
                Tip = tip,
                Kind = "Cancel",
                Key = default,
                Timestamp = timestampSeconds,
            });
            return accepted;
        }


        /// <summary>Counter snapshot (confirmed/duplicate/missed/cancelled/stale).</summary>
        public void Counters(out int confirmed, out int duplicate, out int missed,
            out int cancelled, out int staleUp) =>
            ingress.Counters(out confirmed, out duplicate, out missed,
                out cancelled, out staleUp);

        /// <summary>Clears the session (new text, new trace).</summary>
        public void ResetSession()
        {
            ingress.ResetSession();
            trace.Clear();
            nextEpisodeId = 1;
        }
    }
}
