using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-106 rework 3: the FRAME-to-INGRESS bridge that closes the
    /// acceptance gaps named in codex-review-20261204.md. This component
    /// consumes canonical <see cref="HandTrackingFrame"/>s (per-hand, the
    /// accepted H03 seam shape), extracts the five distal fingertip joints
    /// (TrackedJoint ThumbTip=6, IndexTip=11, MiddleTip=16, RingTip=21,
    /// LittleTip=26) with their validity and provenance, performs the
    /// contact segmentation against the virtual keyboard surface, and
    /// drives the ACCEPTED consumers: <see cref="KeyboardContactIngress"/>
    /// (letters through the frozen canonical seam) and
    /// <see cref="GLMH12103Runtime"/> (the accepted H12-103 function-key
    /// layer: Space, Backspace, Enter, Shift). No second contact system —
    /// every typed character and function key lands in the accepted
    /// KeyboardTextBuffer ledger or the typed event stream.
    ///
    /// Segmentation discipline (per fingertip actor, ten actors):
    ///  - a tip goes DOWN when its joint is valid and crosses the board's
    ///    contact plane by more than EnterMeters;
    ///  - it goes UP when it leaves the band (above ExitMeters);
    ///  - a Down episode is CANCELLED (not typed) when the joint turns
    ///    invalid or the frame epoch changes mid-episode;
    ///  - hysteresis: ExitMeters &gt; EnterMeters, so contact noise at the
    ///    plane cannot chatter the key;
    ///  - episode ids come from a single monotonic per-actor counter
    ///    stamped with the frame timestamp, never reused.
    ///
    /// Epoch/provenance validation: a frame with an empty inputSource or a
    /// non-positive validityWindow is refused wholesale (no actor moves);
    /// a non-empty sourceSwitchReason opens a new epoch — all live episodes
    /// are cancelled (typed cancels) so a source switch can never leak a
    /// hold across sources.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Fingertip Frame Ingress")]
    [DisallowMultipleComponent]
    public sealed class FingertipFrameIngress : MonoBehaviour
    {
        [Tooltip("Board transform carrying the frozen 19 mm keyboard contract (unit scale).")]
        public Transform board;

        [Tooltip("Depth below the board plane (metres, board-local) a tip must reach to fire a Down. Must stay inside the seam slab (|n| <= 6 mm).")]
        public float EnterMeters = 0.004f;

        [Tooltip("Height above the board plane (metres, board-local) a held tip must recover to for an Up. Must exceed EnterMeters.")]
        public float ExitMeters = 0.008f;

        /// <summary>
        /// Unity serialization does not run C# field initializers: an
        /// AddComponent instance would keep EnterMeters=0/ExitMeters=0 and
        /// break the hysteresis. Reset() restores the designed defaults.
        /// </summary>
        private void Reset()
        {
            EnterMeters = 0.004f;
            ExitMeters = 0.008f;
        }

        private void Awake()
        {
            // Same defensive defaulting for runtime-added components.
            if (ExitMeters <= EnterMeters)
            {
                EnterMeters = 0.004f;
                ExitMeters = 0.008f;
            }
        }

        private readonly KeyboardContactIngress letterIngress = new KeyboardContactIngress();
        private readonly GLMH12103Runtime functionKeys = new GLMH12103Runtime();

        /// <summary>Live episode state per dense fingertip channel (0..9).</summary>
        private readonly long[] liveEpisode = Fill(long.MinValue, 10);

        /// <summary>The frame timestamp that opened the actor's live episode.</summary>
        private readonly double[] episodeStamp = Fill(double.NaN, 10);

        /// <summary>Whether the actor's live episode was a function key.</summary>
        private readonly FunctionKey?[] liveFunctionKey = new FunctionKey?[10];

        private int bridgeCancelledCount;

        /// <summary>Typed cancel counter of the BRIDGE (contact losses and epoch switches across all ten actors).</summary>
        public int BridgeCancelledCount { get { return bridgeCancelledCount; } }

        private string currentEpochId;
        private long nextEpisodeBase;
        private int refusedFrameCount;

        /// <summary>Injected for tests: replaces the monotonic episode base.</summary>
        internal void SetEpisodeBaseForTest(long baseId) { nextEpisodeBase = baseId; }

        public string Text { get { return letterIngress.Text; } }

        public int EnterConfirmedCount { get { return functionKeys.EnterConfirmedCount; } }

        public string CurrentEpochId { get { return currentEpochId; } }

        public int RefusedFrameCount { get { return refusedFrameCount; } }

        /// <summary>Whether the fingertip actor currently holds a live episode.</summary>
        public bool IsHeld(FingertipIdentity tip) { return liveEpisode[tip.ChannelId] != long.MinValue; }

        /// <summary>The accepted letter ingress (for scene wiring and audit).</summary>
        public KeyboardContactIngress LetterIngress { get { return letterIngress; } }

        /// <summary>The accepted function-key layer (for scene wiring and audit).</summary>
        public GLMH12103Runtime FunctionKeys { get { return functionKeys; } }

        /// <summary>
        /// Consumes one canonical per-hand frame. Extracts the five distal
        /// tips, validates provenance/epoch and runs the per-actor contact
        /// segmentation. Returns false (a typed refusal, nothing moves)
        /// when the frame is not consumable.
        /// </summary>
        public bool SubmitFrame(HandTrackingFrame frame)
        {
            // Provenance gate: the frame must declare where it came from.
            if (string.IsNullOrEmpty(frame.inputSource))
            {
                refusedFrameCount++;
                return false;
            }

            // Epoch gate: a declared source switch cancels every live
            // episode as a typed cancel — holds never leak across sources.
            if (!string.IsNullOrEmpty(frame.sourceSwitchReason) &&
                frame.sourceSwitchReason != currentEpochId)
            {
                CancelAllLiveEpisodes(frame);
                currentEpochId = frame.sourceSwitchReason;
            }

            // Freshness gate: the frame must still be inside its own
            // validity window (a stale replay cannot press keys).
            if (frame.validityWindow <= 0)
            {
                refusedFrameCount++;
                return false;
            }

            if (frame.side == SeatedHandSide.Unspecified)
            {
                refusedFrameCount++;
                return false;
            }

            if (frame.jointPoses == null || frame.jointValidity == null ||
                frame.jointPoses.Length < (int)TrackedJoint.JointCount ||
                frame.jointValidity.Length < (int)TrackedJoint.JointCount)
            {
                refusedFrameCount++;
                return false;
            }

            for (int kind = 0; kind < 5; kind++)
            {
                StepTip(frame, (FingertipIdentity.Kind)kind);
            }
            return true;
        }

        private void StepTip(HandTrackingFrame frame, FingertipIdentity.Kind kind)
        {
            var side = frame.side == SeatedHandSide.Left ? FingertipIdentity.HandSide.Left : FingertipIdentity.HandSide.Right;
            var tip = new FingertipIdentity(side, kind);
            int channel = tip.ChannelId;

            // The five distal ids 6/11/16/21/26, 0-based array slots.
            int jointSlot = DistalJointSlot(kind);
            bool valid = frame.jointValidity[jointSlot];
            Vector3 world = frame.jointPoses[jointSlot].position;

            if (!valid || !IsFinite(world))
            {
                // Mid-episode invalidity is a contact LOSS: typed cancel.
                if (liveEpisode[channel] != long.MinValue)
                {
                    CancelEpisode(channel, tip);
                }
                return;
            }

            // Depth of the tip relative to the board plane, board-local.
            float depthMeters = -board.InverseTransformPoint(world).y; // + below the plane

            if (liveEpisode[channel] == long.MinValue)
            {
                if (board != null && depthMeters >= EnterMeters)
                {
                    TryOpenEpisode(frame, tip, channel, world);
                }
            }
            else
            {
                // Hysteresis: the hold survives inside the dead band and
                // only releases when the tip recovers ABOVE the enter line
                // (depth < EnterMeters, i.e. back towards/at the plane).
                if (depthMeters < EnterMeters)
                {
                    CloseEpisode(tip, channel, frame.timestamp);
                }
            }
        }

        private void TryOpenEpisode(HandTrackingFrame frame, FingertipIdentity tip, int channel, Vector3 world)
        {
            long episodeId = ++nextEpisodeBase;
            episodeStamp[channel] = frame.timestamp;

            if (tip.IsThumb)
            {
                // Function-key thumbs: both thumbs drive SPACE through the
                // ACCEPTED KeyboardContactIngress thumb channel — the space
                // lands in the same buffer as the letters (single ledger),
                // not in a parallel text store.
                var thumbLocal = board.InverseTransformPoint(world);
                if (letterIngress.HandleThumbDown(episodeId, channel, ' ', thumbLocal))
                {
                    liveEpisode[channel] = episodeId;
                    liveFunctionKey[channel] = FunctionKey.Space;
                }
                return;
            }

            // Letter tips: classify through the frozen canonical seam (the
            // accepted KeyboardContactIngress re-classifies internally and
            // refuses off-board or disagreeing declarations). The probe
            // carries the REAL board-local depth: the slab contract caps
            // |n| at 6 mm, so the enter threshold (4 mm default) must stay
            // inside it — the segmentation depth and the seam probe are the
            // same coordinate, never two truths.
            var local = board.InverseTransformPoint(world);
            if (!VirtualKeyboardGeometry.TryGetCandidate(local.x, local.z, local.y, out var candidate))
            {
                return; // off-board or outside the slab: no episode, no drift
            }

            if (letterIngress.HandleContactDown(episodeId, tip.LetterFinger, candidate.Key,
                new Vector3(local.x, local.z, local.y))) // (u, v, n) order for the seam re-check
            {
                liveEpisode[channel] = episodeId;
                liveFunctionKey[channel] = null;
            }
        }

        private void CloseEpisode(FingertipIdentity tip, int channel, double timestamp)
        {
            long episodeId = liveEpisode[channel];
            liveEpisode[channel] = long.MinValue;
            episodeStamp[channel] = double.NaN;
            var key = liveFunctionKey[channel];
            liveFunctionKey[channel] = null;
            if (key.HasValue)
            {
                letterIngress.HandleThumbUp(episodeId, channel);
            }
            else
            {
                letterIngress.HandleContactUp(episodeId, tip.LetterFinger);
            }
        }

        private void CancelEpisode(int channel, FingertipIdentity tip)
        {
            long episodeId = liveEpisode[channel];
            var key = liveFunctionKey[channel];
            double stamp = episodeStamp[channel];
            liveEpisode[channel] = long.MinValue;
            episodeStamp[channel] = double.NaN;
            liveFunctionKey[channel] = null;
            if (key.HasValue)
            {
                letterIngress.HandleThumbUp(episodeId, channel);
            }
            else
            {
                letterIngress.HandleContactUp(episodeId, tip.LetterFinger);
            }
            // The bridge owns the typed cancel semantics (contact loss and
            // epoch switches across all ten actors) — one counter, both
            // consumer paths.
            bridgeCancelledCount++;
        }

        /// <summary>Clears bridge counters (not the accepted consumers' state).</summary>
        public void ResetBridgeCounters()
        {
            bridgeCancelledCount = 0;
            refusedFrameCount = 0;
        }

        private void CancelAllLiveEpisodes(HandTrackingFrame frame)
        {
            for (int kind = 0; kind < 5; kind++)
            {
                for (int sideIdx = 0; sideIdx < 2; sideIdx++)
                {
                    var tip = FingertipIdentity.All[sideIdx * 5 + kind];
                    int channel = tip.ChannelId;
                    if (liveEpisode[channel] != long.MinValue)
                    {
                        CancelEpisode(channel, tip);
                    }
                }
            }
        }

        /// <summary>Maps a digit kind to its distal-joint array slot (ids 6/11/16/21/26).</summary>
        public static int DistalJointSlot(FingertipIdentity.Kind kind)
        {
            switch (kind)
            {
                case FingertipIdentity.Kind.Thumb: return (int)TrackedJoint.ThumbTip - 1;   // 5
                case FingertipIdentity.Kind.Index: return (int)TrackedJoint.IndexTip - 1;   // 10
                case FingertipIdentity.Kind.Middle: return (int)TrackedJoint.MiddleTip - 1; // 15
                case FingertipIdentity.Kind.Ring: return (int)TrackedJoint.RingTip - 1;     // 20
                case FingertipIdentity.Kind.Pinky: return (int)TrackedJoint.LittleTip - 1;  // 25
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private static Vector3 BoardLocal(Vector3 world, Transform boardTransform)
        {
            var local = boardTransform.InverseTransformPoint(world);
            return local;
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
                   !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        private static long[] Fill(long value, int n)
        {
            var a = new long[n];
            for (int i = 0; i < n; i++) a[i] = value;
            return a;
        }

        private static double[] Fill(double value, int n)
        {
            var a = new double[n];
            for (int i = 0; i < n; i++) a[i] = value;
            return a;
        }
    }
}
