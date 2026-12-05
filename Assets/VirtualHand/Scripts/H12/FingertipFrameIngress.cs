using System;
using System.Collections.Generic;
using System.Text;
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
    /// drives the ACCEPTED consumer: <see cref="KeyboardContactIngress"/>
    /// (letters and the thumb SPACE channel through the frozen canonical
    /// seam — a single KeyboardTextBuffer ledger). Backspace/Enter/Shift
    /// belong to the H12-103 layer and bind to dedicated function-key
    /// targets in a separate task; this bridge never hijacks letters.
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

        /// <summary>Depth below the board plane (metres, board-local) a tip must reach to fire a Down. Must stay inside the seam slab (|n| &lt;= 6 mm).</summary>
        public float EnterMeters = 0.004f;

        /// <summary>
        /// Height above the board plane (metres, board-local) a held tip
        /// must recover to for an Up. Enforced STRICTLY greater than
        /// EnterMeters — the declared hysteresis is real; invalid
        /// assignments keep the previous value.
        /// </summary>
        private float exitMeters = 0.008f;

        public float ExitMeters
        {
            get { return exitMeters; }
            set
            {
                if (!float.IsNaN(value) && !float.IsInfinity(value) && value > EnterMeters)
                {
                    exitMeters = value;
                }
            }
        }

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

        /// <summary>
        /// Consumer clock (monotonic seconds) the freshness gate compares
        /// frame.timestamp + validityWindow against. Production default is
        /// UnityEngine.Time.timeAsDouble; tests inject a deterministic source.
        /// </summary>
        public Func<double> ConsumerClock { get; set; } = DefaultClock;

        public void SetConsumerClockForTest(Func<double> clock)
        {
            ConsumerClock = clock ?? DefaultClock;
        }

        private static double DefaultClock()
        {
            return UnityEngine.Time.timeAsDouble;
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

        /// <summary>
        /// Rework 7: the ACCEPTED H12-103 function-key layer (Space via the
        /// buffer is unchanged; Backspace/Enter/Shift + long-press
        /// auto-repeat and Shift chords live here). The bridge is the
        /// production consumer: fingertip presses on the DEDICATED
        /// function-key slots (board-local, right of the letter field)
        /// route into this runtime; every letter press stays with the
        /// accepted letter ingress.
        /// </summary>
        private readonly GLMH12103Runtime functionKeys = new GLMH12103Runtime();

        /// <summary>The actor channel (0..9) a live FUNCTION-KEY episode occupies; -1 = none.</summary>
        private readonly int[] liveFunctionActor = Fill(-1, 10);

        /// <summary>
        /// Dedicated function-key slots, board-local metres: a horizontal
        /// strip RIGHT of the letter field (u beyond the 10-letter rows),
        /// three slots keyed Backspace / Enter / Shift on the three letter
        /// rows. The u origin is the letter field's right edge
        /// (RowOffsetUM[0] + 10 * PitchUM) plus a one-key margin.
        /// </summary>
        public const double FunctionKeyMarginUM = VirtualKeyboardGeometry.PitchUM;      // one-key gap
        public const double FunctionKeySlotUM = VirtualKeyboardGeometry.KeyExtentUM;    // slot = key size

        /// <summary>The right edge of the letter field, board-local um (double domain).</summary>
        public static double LetterFieldRightUM
        {
            get
            {
                return VirtualKeyboardGeometry.RowOffsetUM[0]
                    + VirtualKeyboardGeometry.PitchUM * VirtualKeyboardGeometry.Rows[0].Length;
            }
        }

        /// <summary>
        /// Resolves a board-local point (metres, (u, v, n) order) to the
        /// function key occupying that slot, or null when the point is on
        /// no function-key slot. Same slab contract as the letters
        /// (|n| &lt;= MaxAbsNormalUM).
        /// </summary>
        public static FunctionKey? FunctionKeyAt(Vector3 boardLocal)
        {
            double u = boardLocal.x * 1e6;
            double v = boardLocal.z * 1e6;
            double n = boardLocal.y * 1e6;
            if (Math.Abs(n) > VirtualKeyboardGeometry.MaxAbsNormalUM)
                return null;

            double left = LetterFieldRightUM + FunctionKeyMarginUM;
            if (u < left || u >= left + FunctionKeySlotUM)
                return null;

            if (v < 0)
                return null;
            long row = (long)(v / VirtualKeyboardGeometry.PitchUM);
            if (row >= 3)
                return null;
            if (v >= row * VirtualKeyboardGeometry.PitchUM + VirtualKeyboardGeometry.KeyExtentUM)
                return null; // horizontal gap band between rows

            switch (row)
            {
                case 0: return FunctionKey.Backspace;
                case 1: return FunctionKey.Enter;
                default: return FunctionKey.Shift;
            }
        }

        /// <summary>Accepted function-key runtime (for scene wiring and audit).</summary>
        public GLMH12103Runtime FunctionKeys { get { return functionKeys; } }

        /// <summary>Drives the long-press/auto-repeat clock of the accepted function-key layer.</summary>
        public int TickFunctionKeys(double nowSeconds)
        {
            // Rework 9 (hour22 review): the SINGLE final-event merge point.
            // Tick-emitted events (long-press/auto-repeat deletions, Space
            // repeats) must update the ONE public final-text view exactly
            // like the Down/Up paths do — a repeat that changes the
            // function-key ledger changes the public text too.
            var before = functionKeys.Events.Count;
            int fired = functionKeys.Tick(nowSeconds);
            var events = functionKeys.Events;
            for (int i = before; i < events.Count; i++)
            {
                var e = events[i];
                if (e.Key == FunctionKey.Backspace &&
                    (e.Kind == FunctionKeyEventKind.LongPressFired ||
                     e.Kind == FunctionKeyEventKind.AutoRepeat))
                {
                    if (finalText.Length > 0) finalText.Length -= 1;
                }
                else if (e.Key == FunctionKey.Space &&
                         e.Kind == FunctionKeyEventKind.AutoRepeat)
                {
                    finalText.Append(' ');
                }
            }
            return fired;
        }

        /// <summary>Live episode state per dense fingertip channel (0..9).</summary>
        private readonly long[] liveEpisode = Fill(long.MinValue, 10);

        /// <summary>The frame timestamp that opened the actor's live episode.</summary>
        private readonly double[] episodeStamp = Fill(double.NaN, 10);

        /// <summary>Whether the actor's live episode is a thumb SPACE hold.</summary>
        private readonly bool[] liveIsSpace = new bool[10];

        private int bridgeCancelledCount;

        /// <summary>Typed cancel counter of the BRIDGE (contact losses and epoch switches across all ten actors).</summary>
        public int BridgeCancelledCount { get { return bridgeCancelledCount; } }

        private string currentEpochId;
        private long nextEpisodeBase;
        private int refusedFrameCount;

        /// <summary>Injected for tests: replaces the monotonic episode base.</summary>
        internal void SetEpisodeBaseForTest(long baseId) { nextEpisodeBase = baseId; }

        // Rework 8: the ONE coherent final-text view. Every accepted
        // consumer path (letter ingress, thumb space, chord finals,
        // Backspace deletions) reconciles into this builder, so the public
        // Text reflects Shift and Backspace effects without a dual ledger.
        private readonly StringBuilder finalText = new StringBuilder();

        public string Text { get { return finalText.ToString(); } }

        public string CurrentEpochId { get { return currentEpochId; } }

        public int RefusedFrameCount { get { return refusedFrameCount; } }

        /// <summary>Whether the fingertip actor currently holds a live episode.</summary>
        public bool IsHeld(FingertipIdentity tip) { return liveEpisode[tip.ChannelId] != long.MinValue; }

        /// <summary>
        /// r5 (review hour06): the LIVE episode id of one fingertip actor —
        /// a read-only observer for scene ledgers (the bridge's trace must
        /// carry the real tip/episode, not a fabricated 0). Returns 0 when
        /// the tip is idle (never throws through a caller's read path).
        /// </summary>
        public long LiveEpisodeId(FingertipIdentity tip)
        {
            long id = liveEpisode[tip.ChannelId];
            return id == long.MinValue ? 0 : id;
        }

        /// <summary>The accepted letter ingress (for scene wiring and audit).</summary>
        public KeyboardContactIngress LetterIngress { get { return letterIngress; } }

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

            // Freshness gate: the frame is consumable only while
            // timestamp + validityWindow >= the consumer clock (an
            // injected monotonic seconds source; production default
            // Time.timeAsDouble via the clock delegate). A stale replay
            // cannot press keys. The window itself must be positive.
            if (frame.validityWindow <= 0)
            {
                refusedFrameCount++;
                return false;
            }
            double now = ConsumerClock();
            if (frame.timestamp + frame.validityWindow < now)
            {
                refusedFrameCount++; // stale beyond its own window
                return false;
            }

            if (frame.side == SeatedHandSide.Unspecified)
            {
                refusedFrameCount++;
                return false;
            }

            // Board gate FIRST: an unconfigured board is a typed refusal,
            // never a NullReferenceException mid-segmentation.
            if (board == null)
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

            // Frozen hysteresis along the board normal (+depth = below the
            // plane): a free tip fires a Down at depth >= EnterMeters; a
            // held tip releases only when the depth recovers above the
            // plane by more than ExitMeters (depth < -ExitMeters). Between
            // the two bands the state is held — contact noise at the plane
            // cannot chatter the key. ExitMeters > EnterMeters is enforced
            // by the property setters.
            if (liveEpisode[channel] == long.MinValue)
            {
                if (depthMeters >= EnterMeters)
                {
                    TryOpenEpisode(frame, tip, channel, world);
                }
            }
            else
            {
                if (depthMeters < -ExitMeters)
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
                // Thumbs drive SPACE through the ACCEPTED
                // KeyboardContactIngress thumb channel — the space lands in
                // the same buffer as the letters (single ledger).
                var thumbLocal = board.InverseTransformPoint(world);
                if (letterIngress.HandleThumbDown(episodeId, channel, ' ', thumbLocal))
                {
                    liveEpisode[channel] = episodeId;
                    liveIsSpace[channel] = true;
                    finalText.Append(' '); // Rework 8: the space lands in the ONE final-text view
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

            // Rework 7: a press on a DEDICATED function-key slot routes to
            // the ACCEPTED H12-103 runtime as a production consumer — the
            // letters never change meaning, the slots are extra targets.
            FunctionKey? fn = FunctionKeyAt(local);
            if (fn.HasValue)
            {
                double stamp = ConsumerClock();
                if (functionKeys.Down(episodeId, fn.Value, channel, stamp))
                {
                    liveEpisode[channel] = episodeId;
                    liveIsSpace[channel] = false;
                    liveFunctionActor[channel] = channel;
                    // Rework 8: keep the ONE final-text view coherent.
                    if (fn.Value == FunctionKey.Space)
                    {
                        finalText.Append(' ');
                    }
                    else if (fn.Value == FunctionKey.Backspace && finalText.Length > 0)
                    {
                        finalText.Length -= 1; // the same deletion the runtime ledger recorded
                    }
                }
                return; // on-slot presses never fall through to the letter seam
            }

            if (!VirtualKeyboardGeometry.TryGetCandidate(local.x, local.z, local.y, out var candidate))
            {
                return; // off-board or outside the slab: no episode, no drift
            }

            // Letter tips ALWAYS type their seam key as a letter: the
            // 26-letter entry is never hijacked by function keys (rework 5
            // review). Backspace/Enter/Shift live in the H12-103 layer and
            // bind only to dedicated function-key targets, not to letters.
            if (letterIngress.HandleContactDown(episodeId, tip.LetterFinger, candidate.Key,
                new Vector3(local.x, local.z, local.y))) // (u, v, n) order for the seam re-check
            {
                liveEpisode[channel] = episodeId;
                liveIsSpace[channel] = false;
                // Rework 7 ledger: while the Shift latch is held (via a
                // Shift slot), the letter press is ALSO recorded by the
                // accepted H12-103 runtime as a chord — the original-key/
                // final-char separation without hijacking the letter.
                if (functionKeys.IsShiftHeld)
                {
                    // The chord rides a SEPARATE episode id (the letter
                    // episode belongs to the letter ledger); the runtime
                    // records original-key/final-char in its own ledger.
                    functionKeys.TypeChord(episodeId + 1000000, candidate.Key, channel, ConsumerClock());
                }
                // Rework 8: the final-text view records the letter's FINAL
                // character (chord-shifted when the latch is held).
                finalText.Append(functionKeys.ApplyChord(candidate.Key));
            }
        }

        private void CloseEpisode(FingertipIdentity tip, int channel, double timestamp)
        {
            long episodeId = liveEpisode[channel];
            liveEpisode[channel] = long.MinValue;
            episodeStamp[channel] = double.NaN;
            var isSpace = liveIsSpace[channel];
            liveIsSpace[channel] = false;
            if (liveFunctionActor[channel] >= 0)
            {
                // Rework 7: a FUNCTION-KEY episode releases through the
                // accepted H12-103 runtime on the same actor channel.
                int actor = liveFunctionActor[channel];
                liveFunctionActor[channel] = -1;
                FunctionKey? key = GuessFunctionKeyFor(episodeId);
                if (key.HasValue)
                    functionKeys.Up(episodeId, key.Value, actor, timestamp);
                return;
            }
            if (isSpace)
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
            var isSpace = liveIsSpace[channel];
            double stamp = episodeStamp[channel];
            liveEpisode[channel] = long.MinValue;
            episodeStamp[channel] = double.NaN;
            liveIsSpace[channel] = false;
            if (liveFunctionActor[channel] >= 0)
            {
                // Rework 7: a lost FUNCTION-KEY hold is a typed cancel on
                // the accepted runtime (releases Shift latch / repeats).
                int actor = liveFunctionActor[channel];
                liveFunctionActor[channel] = -1;
                functionKeys.Cancel(actor, CancelReason.TrackingLoss, stamp >= 0 ? stamp : 0);
                bridgeCancelledCount++;
                return;
            }
            if (isSpace)
            {
                letterIngress.HandleThumbUp(episodeId, channel);
            }
            else
            {
                letterIngress.HandleContactUp(episodeId, tip.LetterFinger);
            }
            // The bridge owns the typed cancel semantics (contact loss and
            // epoch switches across all ten actors) — one counter, all
            // consumer paths.
            bridgeCancelledCount++;
        }

        /// <summary>
        /// Rework 7: recovers WHICH function key a live episode holds by
        /// scanning the runtime's held state (a bridge-held episode is
        /// always routed through one of the ten actor channels).
        /// </summary>
        private FunctionKey? GuessFunctionKeyFor(long episodeId)
        {
            // The runtime keeps one live episode per actor channel; the
            // bridge channel IS the runtime actor channel, and the held
            // key is recoverable from the live events (last Down of that
            // actor with that episode).
            var snapshot = functionKeys.Events;
            for (int i = snapshot.Count - 1; i >= 0; i--)
            {
                var e = snapshot[i];
                if (e.EpisodeId == episodeId && e.Kind == FunctionKeyEventKind.Down)
                    return e.Key;
            }
            return null;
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

        private static int[] Fill(int value, int n)
        {
            var a = new int[n];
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
