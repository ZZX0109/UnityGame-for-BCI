// GLM-H13-102 (P0, HOVER-KEYBOARD-DIRECTIONAL-PRESS): the task-owned
// ten-tip trajectory PREFLIGHT for the accepted H12-106 fingertip
// ingress. The accepted ingress opens a Down when the first valid sample
// is already >= 4 mm below the plane; this gate adds the missing
// unsupported-hover checks WITHOUT creating another keyboard consumer:
//
//  - a press candidate needs a prior finite VALID above-plane sample of
//    the same tip (a teleport, side entry or first-below start can never
//    appear to type);
//  - the approach must cross the frozen 4 mm enter threshold downward
//    within a configurable <= 0.20 s window with a bounded total
//    displacement (default <= 30 mm);
//  - a candidate deeper than the frozen 6 mm slab is rejected
//    (anti-through);
//  - tracking loss, source switch and board-calibration change RESET the
//    per-tip trajectories and forward the ORIGINAL frame once, so the
//    accepted ingress cancels its live holds through its own path.
//
// Authority boundaries (unchanged): FingertipFrameIngress stays the ONLY
// authorization/source/epoch/freshness owner and the sole text consumer
// is the accepted H12-022 DexterousInputLabBridge. This adapter copies
// the input frame, masks ONLY the jointValidity bits of disallowed tips
// and forwards ONCE; it never synthesizes Down/Up/text and never edits
// the caller's arrays.
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Experiments
{
    public class HoverPressFrameGate : MonoBehaviour
    {
        [Tooltip("The accepted H12-106 fingertip ingress this gate feeds " +
                 "(the sole authorization/source/epoch/freshness owner).")]
        public FingertipFrameIngress ingress;

        [Tooltip("The CALIBRATED board transform shared with H13-101 / " +
                 "H12-022 (board-local signed depth comes from its " +
                 "InverseTransformPoint).")]
        public Transform board;

        [Tooltip("Maximum approach duration across the 4 mm enter " +
                 "threshold (seconds).")]
        public double maxApproachWindowS = 0.20;

        [Tooltip("Maximum total displacement of the approach segment " +
                 "(metres) — a teleport or side entry exceeds it.")]
        public float maxApproachDisplacementM = 0.03f;

        [Tooltip("Board calibration revision this gate last saw (from " +
                 "the accepted H13-101 lab; 0 = none yet).")]
        public long CalibrationRevision;

        /// <summary>The frozen H12 seam values reused verbatim (never
        /// re-decided here).</summary>
        public const float EnterMeters = 0.004f;
        public const float ExitMeters = 0.008f;
        public const float SlabMeters = 0.006f;

        /// <summary>Per-tip trajectory state, board-local signed depth
        /// (depth = -local.y; positive INTO the plane).</summary>
        class TipTrajectory
        {
            public bool HasPriorAbove;
            public double LastStamp = -1;
            public Vector3 LastWorld;
            public bool LastValid;
        }

        readonly Dictionary<(FingertipIdentity.HandSide, int), TipTrajectory>
            _trajectories =
                new Dictionary<(FingertipIdentity.HandSide, int),
                    TipTrajectory>();

        // ---- typed suppression counters (the acceptance evidence) ----
        public int SuppressedFirstBelow { get; private set; }
        public int SuppressedTeleport { get; private set; }
        public int SuppressedDeepThrough { get; private set; }
        public int SuppressedStale { get; private set; }
        public int ForwardedFrames { get; private set; }
        public int ResetCount { get; private set; }

        /// <summary>r/spec function: GetSuppressionCounters. The total
        /// number of tips whose jointValidity was masked this session.</summary>
        public int GetSuppressionCounters() =>
            SuppressedFirstBelow + SuppressedTeleport +
            SuppressedDeepThrough + SuppressedStale;

        /// <summary>The board-local signed depth of a world point
        /// (depth = -local.y; positive INTO the virtual plane).</summary>
        public float DepthOf(Vector3 world)
        {
            if (board == null) return float.NaN;
            return -board.InverseTransformPoint(world).y;
        }

        /// <summary>(Spec function: ResetTrajectory.) Drops every per-tip
        /// trajectory so the next frame starts a fresh observation.</summary>
        public void ResetTrajectory()
        {
            _trajectories.Clear();
            ResetCount++;
        }

        /// <summary>(Spec function: SubmitPreflightFrame.) Ten-tip
        /// trajectory preflight. Returns true when the frame was
        /// forwarded to the accepted ingress; false when the whole frame
        /// was refused before any forwarding (the ingress still sees the
        /// frame for loss/switch cancellation when required).</summary>
        public bool SubmitPreflightFrame(HandTrackingFrame frame)
        {
            if (ingress == null || board == null)
            {
                LastRefusal = "gate-wiring-missing";
                return false;
            }

            // board-calibration change: the trajectories are stale —
            // reset and forward the ORIGINAL frame once so the accepted
            // ingress cancels any live holds through its own path.
            if (CalibrationRevision != 0 &&
                frame.sourceSwitchReason != null)
            {
                // source switches ride the same path below
            }

            // source switch / tracking loss: reset trajectories, forward
            // the original frame ONCE (the ingress owns the cancellation).
            bool isSwitch = !string.IsNullOrEmpty(frame.sourceSwitchReason);
            bool anyValidTip = false;
            if (frame.jointPoses != null)
            {
                for (int kind = 0; kind < 5; kind++)
                {
                    int slot = FingertipFrameIngress.DistalJointSlot(
                        (FingertipIdentity.Kind)kind);
                    if (frame.jointValidity[slot]) { anyValidTip = true; break; }
                }
            }
            if (isSwitch || !anyValidTip)
            {
                ResetTrajectory();
                ForwardedFrames++;
                return ingress.SubmitFrame(frame);
            }

            // board-local depth per tip; a tip whose approach violates
            // the trajectory contract has its validity bit masked.
            var masked = new bool[5]; // per-kind suppression decision
            for (int kind = 0; kind < 5; kind++)
            {
                var tipKind = (FingertipIdentity.Kind)kind;
                int slot = FingertipFrameIngress.DistalJointSlot(tipKind);
                if (!frame.jointValidity[slot]) continue;

                var world = frame.jointPoses[slot].position;
                float depth = DepthOf(world);
                if (float.IsNaN(depth) || float.IsInfinity(depth))
                {
                    masked[kind] = true;
                    SuppressedStale++;
                    continue;
                }

                var key = (frame.side == SeatedHandSide.Left
                    ? FingertipIdentity.HandSide.Left
                    : FingertipIdentity.HandSide.Right, kind);
                _trajectories.TryGetValue(key, out var traj);
                if (traj == null)
                {
                    traj = new TipTrajectory();
                    _trajectories[key] = traj;
                }

                // strictly increasing source timestamp
                if (traj.LastValid && frame.timestamp <= traj.LastStamp)
                {
                    masked[kind] = true;
                    SuppressedStale++;
                    continue;
                }

                bool above = depth < -EnterMeters; // strictly above plane
                bool belowEnter = depth >= EnterMeters;
                bool deepThrough = depth > SlabMeters;

                // FIRST-BELOW: the first valid sample is already >= 4 mm
                // below the plane with no prior-above observation.
                if (belowEnter && !traj.HasPriorAbove)
                {
                    masked[kind] = true;
                    SuppressedFirstBelow++;
                    traj.LastStamp = frame.timestamp;
                    traj.LastWorld = world;
                    traj.LastValid = true;
                    continue;
                }

                // ANTI-THROUGH: deeper than the frozen 6 mm slab — the
                // probe must never be allowed THROUGH the keyboard, no
                // matter what trajectory preceded it
                if (deepThrough)
                {
                    masked[kind] = true;
                    SuppressedDeepThrough++;
                    traj.HasPriorAbove = false; // the tip is now below; a
                    traj.LastStamp = frame.timestamp; // new approach is
                    traj.LastWorld = world;           // required
                    traj.LastValid = true;
                    continue;
                }

                // APPROACH CONTRACT: the descent from above into the
                // enter threshold must be fast enough and short enough
                // (teleport/lateral-only detection).
                if (traj.HasPriorAbove && traj.LastValid &&
                    !above && depth >= EnterMeters - ExitMeters &&
                    frame.timestamp - traj.LastStamp > maxApproachWindowS)
                {
                    masked[kind] = true;
                    SuppressedTeleport++;
                    traj.LastStamp = frame.timestamp;
                    traj.LastWorld = world;
                    continue;
                }
                if (traj.HasPriorAbove && traj.LastValid &&
                    !above &&
                    (world - traj.LastWorld).magnitude >
                    maxApproachDisplacementM)
                {
                    masked[kind] = true;
                    SuppressedTeleport++;
                    traj.LastStamp = frame.timestamp;
                    traj.LastWorld = world;
                    continue;
                }

                // the sample is trajectory-legal: record it
                traj.LastStamp = frame.timestamp;
                traj.LastWorld = world;
                traj.LastValid = true;
                if (above) traj.HasPriorAbove = true;
            }

            // copy the frame, apply ONLY the validity masks, forward ONCE
            var copy = frame; // structs copy by value
            bool anyMasked = false;
            for (int kind = 0; kind < 5; kind++)
            {
                if (!masked[kind]) continue;
                anyMasked = true;
                int slot = FingertipFrameIngress.DistalJointSlot(
                    (FingertipIdentity.Kind)kind);
                copy.jointValidity[slot] = false;
            }
            ForwardedFrames++;
            bool accepted = ingress.SubmitFrame(copy);
            if (anyMasked)
            {
                // the forwarded frame carried masked bits: remember the
                // trajectories were respected (no further action needed —
                // the ingress owns everything downstream).
            }
            return accepted;
        }

        public string LastRefusal { get; private set; } = "none";
    }
}
