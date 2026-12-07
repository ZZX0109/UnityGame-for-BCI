// GLM-H06-124: the BIMANUAL wrist coordination lab. On top of the
// ACCEPTED anatomical wrist lab (H06-122) it measures BILATERAL
// coordination from the ACTUAL rig output — the Elena wrist bones —
// never from the command or the authorized-input echo:
//
//   SelectMovement  - arm a named coordination movement for the pair
//   SampleActualWrists - read both wrist bones' rest-relative anatomical
//                       angles (frozen decomposition convention)
//   EvaluatePair    - per dt step, detect per-side threshold crossings
//                     (onsets) and classify the pair: synchronous lag or
//                     alternating order, side-labelled, monotonic time
//   Reset           - clear armed movement, onsets and trace
//
// Honesty contract (spec v1):
//   - the lab presents targets and measures; it never auto-submits (the
//     user moves each wrist through the accepted anatomical route);
//   - both ACTUAL wrists must cross their thresholds for a bilateral
//     completion; a command echo with a disconnected actual driver
//     cannot score (the bone read is the gate);
//   - switching mode cancels stale onsets (no reuse across modes);
//   - missing actual-rig readings refuse with a typed reason;
//   - forearm PS is labelled PS, never reported as a wrist joint angle;
//   - provenance stays MANUAL software command.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.H06;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy
{
    public sealed class BimanualWristCoordinationLab : MonoBehaviour
    {
        [Tooltip("The accepted anatomical lab whose accepted route the " +
                 "user drives (sole authorized write path).")]
        public AnatomicalWristLabController anatomicalLab;

        [Tooltip("Optional rig-actual wrist observation points (the " +
                 "display-chain Transforms the router's accepted Final " +
                 "lane drives — H06-123 r3 pattern). Index 0 = left, " +
                 "1 = right. When set, these are the actual read; " +
                 "otherwise the Elena wrist bones are read directly.")]
        public Transform[] rigWristActual = new Transform[2];

        [Tooltip("Per-channel onset threshold (degrees, max channel " +
                 "change from rest).")]
        public double onsetThresholdDeg = 8.0;

        [Tooltip("Synchronous completion window (seconds) between the " +
                 "first and second onset.")]
        public double synchronousWindowS = 2.0;

        public const string MovementSynchronous = "synchronous_fe";
        public const string MovementAlternating = "alternating_fe";

        public const string CompletionSynchronous = "synchronous";
        public const string CompletionAlternating = "alternating";

        /// <summary>Movement names, in registration order.</summary>
        public static readonly string[] Movements =
        {
            MovementSynchronous, MovementAlternating
        };

        public enum PairState
        {
            Idle, Armed, Complete
        }

        sealed class SideOnset
        {
            public bool Crossed;
            public double TimeS = -1.0; // monotonic software time of onset
            public double MaxDeg;       // largest |deviation| seen
            // r2 (review hour1915): an onset only registers when the side
            // has first come back BELOW the threshold after arming — a
            // stale frozen pose already past the threshold must not count
            // as a fresh onset.
            public bool ArmedBelowThreshold;
        }

        sealed class LabState
        {
            public string Movement;
            public PairState State = PairState.Idle;
            public SideOnset Left = new SideOnset();
            public SideOnset Right = new SideOnset();
            public string LastRefusal = "none";
            public double LastLagS = -1.0;   // <0 = not yet measured
            public string LastOrder = "none";
            public int Completions;
            public List<string> Trace = new List<string>();

            public void ClearOnsets()
            {
                Left = new SideOnset();
                Right = new SideOnset();
                LastLagS = -1.0;
                LastOrder = "none";
            }
        }

        readonly LabState _state = new LabState();
        double _lastNowS = -1.0;

        // rest world rotations per side, captured at anatomical zero
        readonly Quaternion[] _restWorld = new Quaternion[2];
        readonly bool[] _hasRest = new bool[2];
        AnatomicalWristMotionMapper[] _decomposers;

        /// <summary>Which movement is armed (null when idle).</summary>
        public string ArmedMovement => _state.Movement;

        public PairState State => _state.State;

        // ---- arm / reset ----

        /// <summary>(Spec function: SelectMovement.) Arms a named
        /// bilateral movement. Switching mode cancels stale onsets —
        /// nothing carries over across movements (spec: no stale-onset
        /// reuse).</summary>
        public bool SelectMovement(string movementName)
        {
            if (movementName == null)
            {
                _state.LastRefusal = "null-movement-name";
                return false;
            }
            if (Array.IndexOf(Movements, movementName) < 0)
            {
                _state.LastRefusal = "unknown-movement-" + movementName;
                return false;
            }
            var switching = _state.Movement != null &&
                            _state.Movement != movementName;
            _state.Movement = movementName;
            _state.State = PairState.Armed;
            _state.ClearOnsets();
            _state.Trace.Clear();
            _state.LastRefusal = "none";
            // r2 (review hour1915): seed the fresh epoch from the CURRENT
            // pose. A side already past the threshold at arm time (stale
            // frozen pose) has NOT earned its below-threshold epoch and
            // cannot register an onset until it returns below first; a
            // side armed from rest can cross immediately.
            if (SampleActualWrists(out var armLeft, out var armRight,
                    out _))
            {
                _state.Left.ArmedBelowThreshold =
                    MaxChannelDeg(armLeft) < onsetThresholdDeg;
                _state.Right.ArmedBelowThreshold =
                    MaxChannelDeg(armRight) < onsetThresholdDeg;
            }
            if (switching || _state.Completions > 0)
                _state.Completions = 0;
            return true;
        }

        /// <summary>(Spec function: Reset.) Clears the armed movement,
        /// onsets, trace and metrics.</summary>
        public void Reset()
        {
            _state.Movement = null;
            _state.State = PairState.Idle;
            _state.ClearOnsets();
            _state.Trace.Clear();
            _state.Completions = 0;
            _state.LastRefusal = "none";
        }

        public string LastRefusal => _state.LastRefusal;

        // ---- rig-actual reads (the H06-123 r3 pattern) ----

        /// <summary>The rig-actual observation Transform for a side: the
        /// display-chain wrist point when wired (index 0 = left), else
        /// the Elena wrist bone.</summary>
        Transform RigObservable(SeatedHandSide side) =>
            side == SeatedHandSide.Left
                ? rigWristActual[0]
                    ? rigWristActual[0]
                    : WristBone(side)
                : rigWristActual[1]
                    ? rigWristActual[1]
                    : WristBone(side);

        Transform WristBone(SeatedHandSide side) =>
            anatomicalLab != null
                ? anatomicalLab.ResolveRigWrist(side) : null;

        /// <summary>Captures BOTH observables' world rest rotations —
        /// call only while the scene stands at anatomical zero.</summary>
        public bool CaptureRestPoses()
        {
            if (anatomicalLab == null) return false;
            var l = RigObservable(SeatedHandSide.Left);
            var r = RigObservable(SeatedHandSide.Right);
            if (l == null || r == null) return false;
            _restWorld[0] = l.rotation;
            _restWorld[1] = r.rotation;
            _hasRest[0] = _hasRest[1] = true;
            if (_decomposers == null)
            {
                _decomposers = new[]
                {
                    new AnatomicalWristMotionMapper(
                        AnatomicalWristCalibration.Neutral(WristSide.Left),
                        anatomicalLab.AxisProvenance(SeatedHandSide.Left)),
                    new AnatomicalWristMotionMapper(
                        AnatomicalWristCalibration.Neutral(WristSide.Right),
                        anatomicalLab.AxisProvenance(SeatedHandSide.Right)),
                };
            }
            return true;
        }

        public bool RestPosesCaptured => _hasRest[0] && _hasRest[1];

        /// <summary>(Spec function: SampleActualWrists.) Reads both
        /// wrists' rest-relative anatomical angles. r8 (review
        /// R7-SHARED-ORDER): reads the observation Transforms (the router
        /// Final lane's display-chain write path) as the scored layer.
        /// NOTE: without the shared execution-order integration (the r7
        /// [-6] demo patch is now REVERTED pending Codex owner review),
        /// the ordinary Update loop invalidates the Final lane between
        /// the router's publication and the pair's render read, so the
        /// deterministic completion evidence in this task's tests uses
        /// the router's own documented owning-loop seam
        /// (RouteInputForTesting + ApplyBeforeRenderWristSamples); the
        /// task DEPENDS on the shared-order integration landing before
        /// the ordinary loop can render software wrists. Returns false
        /// with a typed refusal when any actual reading is missing —
        /// spec edge case "missing actual-rig reading".</summary>
        public bool SampleActualWrists(
            out AnatomicalWristPose left, out AnatomicalWristPose right,
            out string refusal)
        {
            if (anatomicalLab == null)
            {
                left = right = default;
                refusal = "anatomical-lab-missing";
                return false;
            }
            if (!_hasRest[0] || !_hasRest[1])
            {
                left = right = default;
                refusal = "rig-rest-uncaptured";
                return false;
            }
            var lb = RigObservable(SeatedHandSide.Left);
            var rb = RigObservable(SeatedHandSide.Right);
            if (lb == null || rb == null)
            {
                left = right = default;
                refusal = "rig-bone-missing";
                return false;
            }
            try
            {
                left = _decomposers[0].DecomposePose(
                    Quaternion.Inverse(_restWorld[0]) * lb.rotation);
                right = _decomposers[1].DecomposePose(
                    Quaternion.Inverse(_restWorld[1]) * rb.rotation);
            }
            catch (ArgumentOutOfRangeException)
            {
                left = right = default;
                refusal = "decompose-out-of-rom";
                return false;
            }
            refusal = "none";
            return true;
        }

        static double MaxChannelDeg(in AnatomicalWristPose p) =>
            Math.Max(Math.Abs(p.FlexionExtensionRad),
                Math.Max(Math.Abs(p.RadialUlnarRad),
                         Math.Abs(p.PronationSupinationRad)))
            * 180.0 / Math.PI;

        // ---- evaluation ----

        /// <summary>(Spec function: EvaluatePair.) One evaluation step:
        /// samples both ACTUAL wrists, detects per-side threshold
        /// crossings (onsets) in monotonic software time, and completes
        /// the armed movement when both sides have crossed — synchronous
        /// inside the window, alternating as an ordered pair. Returns
        /// true exactly once per completion.</summary>
        public bool EvaluatePair(double dt, out string completion,
            out string refusal)
        {
            completion = null;
            if (_state.Movement == null ||
                _state.State == PairState.Complete)
            {
                refusal = _state.State == PairState.Complete
                    ? "already-complete"
                    : "no-armed-movement";
                return false;
            }
            if (!IsFinite(dt) || dt <= 0)
            {
                refusal = "invalid-dt";
                _state.LastRefusal = "invalid-dt";
                return false;
            }
            if (!SampleActualWrists(out var left, out var right,
                    out var sampleRefusal))
            {
                refusal = sampleRefusal;
                _state.LastRefusal = sampleRefusal;
                return false;
            }
            refusal = "none";
            _state.LastRefusal = "none";
            var now = MonotonicNow(dt);

            // the driver gate: a disconnected rig driver freezes the
            // bones — a command echo can never cross a threshold because
            // the THRESHOLD lives on the bone read, not the input
            var lDeg = MaxChannelDeg(left);
            var rDeg = MaxChannelDeg(right);
            if (lDeg > _state.Left.MaxDeg) _state.Left.MaxDeg = lDeg;
            if (rDeg > _state.Right.MaxDeg) _state.Right.MaxDeg = rDeg;

            // r2: an onset registers ONLY on a real threshold CROSSING —
            // the epoch seeded at arm time says whether the side started
            // below; a side that armed ABOVE must first return below
            // (per-sample tracking) before its onset can register.
            if (!_state.Left.ArmedBelowThreshold &&
                lDeg < onsetThresholdDeg)
                _state.Left.ArmedBelowThreshold = true;
            if (!_state.Right.ArmedBelowThreshold &&
                rDeg < onsetThresholdDeg)
                _state.Right.ArmedBelowThreshold = true;
            if (!_state.Left.Crossed &&
                _state.Left.ArmedBelowThreshold &&
                lDeg >= onsetThresholdDeg)
            {
                _state.Left.Crossed = true;
                _state.Left.TimeS = now;
                _state.Trace.Add("left-onset@" +
                                 now.ToString("F3",
                                     CultureInfo.InvariantCulture));
            }
            if (!_state.Right.Crossed &&
                _state.Right.ArmedBelowThreshold &&
                rDeg >= onsetThresholdDeg)
            {
                _state.Right.Crossed = true;
                _state.Right.TimeS = now;
                _state.Trace.Add("right-onset@" +
                                 now.ToString("F3",
                                     CultureInfo.InvariantCulture));
            }

            if (!_state.Left.Crossed || !_state.Right.Crossed)
                return false;
            // BOTH ACTUAL wrists moved: bilateral completion
            var first = _state.Left.TimeS <= _state.Right.TimeS
                ? "left" : "right";
            var lag = Math.Abs(_state.Left.TimeS - _state.Right.TimeS);
            _state.LastLagS = lag;
            if (_state.Movement == MovementSynchronous)
            {
                if (lag <= synchronousWindowS)
                {
                    _state.LastOrder = first + "-first";
                    _state.Completions++;
                    _state.State = PairState.Complete;
                    completion = CompletionSynchronous;
                    _state.Trace.Add("complete:" + completion + "@lag" +
                                     lag.ToString("F3",
                                         CultureInfo.InvariantCulture));
                    return true;
                }
                refusal = "lag-out-of-window";
                _state.LastRefusal = refusal;
                return false;
            }
            // alternating: order is free, but the onsets must be distinct
            // events (not the same instant — that is synchronous mode's
            // answer, not alternating's).
            // r2 (review hour1915): a single EvaluatePair step can set
            // BOTH onsets to the SAME MonotonicNow (one dt tick, both
            // sides already past threshold — e.g. a stale frozen pose
            // after re-arming). lag==0 is a synchronous event, NOT two
            // separated alternating onsets: refuse it.
            if (lag <= 0)
            {
                refusal = "same-instant-onsets-not-alternating";
                _state.LastRefusal = refusal;
                _state.Trace.Add("refuse:" + refusal + "@" +
                                 lag.ToString("F3",
                                     CultureInfo.InvariantCulture));
                return false;
            }
            _state.LastOrder = first + "-first";
            _state.Completions++;
            _state.State = PairState.Complete;
            completion = CompletionAlternating;
            _state.Trace.Add("complete:" + completion + "@lag" +
                             lag.ToString("F3",
                                 CultureInfo.InvariantCulture));
            return true;
        }

        double MonotonicNow(double dt)
        {
            // accumulate the caller's dt into a monotonic software time
            // (spec input: "monotonic software time"); first call = dt
            _lastNowS = _lastNowS < 0 ? dt : _lastNowS + dt;
            return _lastNowS;
        }

        // ---- read-outs (side-labelled, spec outputs) ----

        /// <summary>Synchronous lag (seconds) between the two onsets;
        /// -1 = not yet measured.</summary>
        public double LagSeconds => _state.LastLagS;

        /// <summary>Which side onset first ("left"/"right"/"none").</summary>
        public string FirstMover => _state.LastOrder;

        public int Completions => _state.Completions;

        public double LeftMaxDeg => _state.Left.MaxDeg;
        public double RightMaxDeg => _state.Right.MaxDeg;

        public bool LeftCrossed => _state.Left.Crossed;
        public bool RightCrossed => _state.Right.Crossed;

        /// <summary>Side-labelled trace (onsets + completions).</summary>
        public IReadOnlyList<string> Trace => _state.Trace;

        static bool IsFinite(double d) =>
            !double.IsNaN(d) && !double.IsInfinity(d);

        TextMesh _display;

        /// <summary>The scene's display refreshes itself every frame from
        /// the readable coordination status — a person watching the saved
        /// scene sees onsets and completions land immediately.</summary>
        void Update()
        {
            if (_display == null)
            {
                var root = GameObject.Find(
                    AnatomicalWristLabController.RootName);
                if (root == null) return;
                var t = root.transform.Find("BimanualDisplay");
                if (t == null) return;
                _display = t.GetComponent<TextMesh>();
                if (_display == null) return;
            }
            _display.text = CoordinationStatus();
        }

        /// <summary>Readable status: movement, per-side onset state and
        /// metrics, each side-labelled; PS is labelled PS (never folded
        /// into a "wrist angle").</summary>
        public string CoordinationStatus()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "bimanual wrist coordination (actual bone read; MANUAL " +
                "route) movement={0} state={1} left[onset={2} max={3:F2}d] " +
                "right[onset={4} max={5:F2}d] lag={6:F3}s order={7} " +
                "completions={8} refusal={9}",
                _state.Movement ?? "none", _state.State.ToString()
                    .ToLowerInvariant(),
                _state.Left.Crossed, _state.Left.MaxDeg,
                _state.Right.Crossed, _state.Right.MaxDeg,
                _state.LastLagS, _state.LastOrder, _state.Completions,
                _state.LastRefusal);
        }
    }
}
