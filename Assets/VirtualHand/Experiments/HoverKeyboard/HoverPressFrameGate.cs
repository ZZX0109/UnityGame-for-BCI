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

        /// <summary>r4: zeroes the typed counters AND the per-tip
        /// trajectories (the saved scene's live feed runs two Updates
        /// before the tests can disable it; each test starts from a
        /// clean diagnostic slate).</summary>
        public void ResetDiagnostics()
        {
            SuppressedFirstBelow = 0;
            SuppressedTeleport = 0;
            SuppressedDeepThrough = 0;
            SuppressedStale = 0;
            ForwardedFrames = 0;
            ResetCount = 0;
            _trajectories.Clear();
        }

        /// <summary>The board-local signed depth of a world point
        /// (depth = -local.y; positive INTO the virtual plane).</summary>
        public float DepthOf(Vector3 world)
        {
            if (board == null) return float.NaN;
            return -board.InverseTransformPoint(world).y;
        }

        bool _pendingCalibrationReset;

        /// <summary>r2 (review hour1415): the owner calls this when the
        /// accepted H13-101 calibration revision CHANGES — the next
        /// preflight resets every trajectory first (the accepted ingress
        /// still sees the original frame for hold cancellation).</summary>
        public void NotifyCalibrationChanged()
        {
            _pendingCalibrationReset = true;
            CalibrationRevision++;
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
            // the gate indexes both arrays up to the distal slots: a
            // null or short array is refused TYPED, never dereferenced
            // (r3 review v9; mirrors the accepted ingress's own guard).
            if (frame.jointPoses == null || frame.jointValidity == null ||
                frame.jointPoses.Length < (int)TrackedJoint.JointCount ||
                frame.jointValidity.Length <
                (int)TrackedJoint.JointCount)
            {
                LastRefusal = "frame-arrays-missing";
                return false;
            }

            // r3 (review v9): a board-CALIBRATION change (the owner
            // writes CalibrationRevision) resets every trajectory and
            // forwards the frame with ALL FIVE distal validity bits
            // masked — depth readings from the OLD calibration cannot
            // be judged (a same-depth re-forward could open or retain
            // a hold), and the accepted ingress types its own
            // CancelEpisode for the masked tips, so live holds are
            // cancelled through the ingress's path.
            if (_pendingCalibrationReset)
            {
                _pendingCalibrationReset = false;
                ResetTrajectory();
                var cancel = frame; // structs copy by value...
                cancel.jointValidity = (bool[])frame.jointValidity.Clone();
                cancel.jointPoses = (Pose[])frame.jointPoses.Clone();
                for (int kind = 0; kind < 5; kind++)
                {
                    cancel.jointValidity[FingertipFrameIngress
                        .DistalJointSlot((FingertipIdentity.Kind)kind)] =
                        false;
                }
                ForwardedFrames++;
                return ingress.SubmitFrame(cancel);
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

            // copy the frame; DEEP-COPY the validity array so the
            // caller's arrays are never mutated (r2 review hour1415),
            // apply ONLY the validity masks, forward ONCE
            var copy = frame; // structs copy by value...
            copy.jointValidity = (bool[])frame.jointValidity.Clone();
            copy.jointPoses = (Pose[])frame.jointPoses.Clone();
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
            return ingress.SubmitFrame(copy);
        }

        public string LastRefusal { get; private set; } = "none";

        // ---- r2 (review hour1415) / r4 (review v12): runtime feed ------
        // Queued runtime frames (bilateral: BOTH hands per Update from
        // the saved lab's HoverPressRuntimeFeed) are consumed through the
        // same preflight path the tests drive.
        readonly Queue<HandTrackingFrame> _queued =
            new Queue<HandTrackingFrame>();

        /// <summary>Queues ONE frame for the gate's own Update feed
        /// (the runtime composition path; tests drive
        /// SubmitPreflightFrame directly). The feed queues the left and
        /// the right hand per tick; the drain order is Left, Right.</summary>
        public void QueueRuntimeFrame(HandTrackingFrame frame)
        {
            _queued.Enqueue(frame);
        }

        /// <summary>Drains every queued runtime frame through the same
        /// preflight path (the Update loop calls this; tests call it
        /// directly for determinism when driving the runtime feed).</summary>
        public void DrainRuntimeFrames()
        {
            bool any = false;
            while (_queued.Count > 0)
            {
                SubmitPreflightFrame(_queued.Dequeue());
                any = true;
            }
            if (any) RefreshStatusScreen();
        }

        void Update() => DrainRuntimeFrames();

        TextMesh _statusScreen;

        /// <summary>r2 (review hour1415): the scene StatusScreen shows
        /// the live typed counters, the committed text and both hands'
        /// provenance banner (bilateral outcome display).</summary>
        void RefreshStatusScreen()
        {
            if (_statusScreen == null)
            {
                var t = transform.Find("StatusScreen");
                if (t == null) return;
                _statusScreen = t.GetComponent<TextMesh>();
            }
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string s = "HOVER PRESS FRAME GATE - preflight";
            s += "\nforwarded=" + ForwardedFrames +
                 " suppressed: firstBelow=" + SuppressedFirstBelow +
                 " teleport=" + SuppressedTeleport +
                 " deepThrough=" + SuppressedDeepThrough +
                 " stale=" + SuppressedStale;
            s += "\ntext=" + (ingress != null ? ingress.Text : "");
            s += "\ncalibrationRevision=" + CalibrationRevision;
            s += "\nsoftware output only - no human input measured";
            _statusScreen.text = s;
        }
    }
}
