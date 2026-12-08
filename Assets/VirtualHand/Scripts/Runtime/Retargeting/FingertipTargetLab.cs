// Task-owned H05-104 r6: interactive fingertip-target lab. Dragging a target
// handle feeds the accepted H05-102 IK provider through the production
// Router/Host route - the lab never writes bone Transforms and never
// instantiates a second Router. One FingertipTargetLab owns one side
// (left or right); the scene builder places two independent labs.
//
// r6 (review rework): the scene now SURVIVES a reopen. The bridge persists
// its wiring (serialized hand-root names + provider scene paths) and
// rebuilds the non-serialized labs/providers in Awake/OnEnable; a runner
// drives the per-frame control route; a status canvas shows residual/
// refusal/reached per target; the handles carry an actual drag handler.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand
{
    /// <summary>Per-target live state shown in the lab UI/report.</summary>
    public sealed class FingertipTargetStatus
    {
        public int Digit;
        public Vector3 TargetPosition;
        public Vector3 AchievedPosition;
        public float ResidualM;
        public bool Reached;
        public string Refusal;

        // Actual values are sampled after the authorized Router/Driver update.
        // Unity world coordinates in this lab use metres, matching the target API.
        public Vector3 ActualPosition;
        public float ActualResidualM;
        public float ActualToleranceM;
        public bool ActualAvailable;
        public bool ActualReached;
        public int ActualFrame = -1;
        public double ActualTimestampS = -1d;
        public string ActualSource = string.Empty;
        public bool InputRouted;
        public AuthorizedHandInputSource InputSource;
        public string InputSourceId = string.Empty;
        public long InputEpoch;
        public long InputRevision;
        public long RoutedEpoch;
        public long RoutedRevision;

        /// <summary>Target position in Unity world axes, metres.</summary>
        public Vector3 TargetPositionWorldM => TargetPosition;
        /// <summary>FK solver prediction in Unity world axes, metres.</summary>
        public Vector3 PredictedPositionWorldM => AchievedPosition;
        /// <summary>Distance from the target to the solver prediction, metres.</summary>
        public float PredictedResidualM => ResidualM;
        /// <summary>Actual Elena endpoint Transform position in Unity world axes, metres.</summary>
        public Vector3 ActualPositionWorldM => ActualPosition;

        public void ClearActualReadback()
        {
            ActualPosition = Vector3.zero;
            ActualResidualM = 0f;
            ActualToleranceM = 0f;
            ActualAvailable = false;
            ActualReached = false;
            ActualFrame = -1;
            ActualTimestampS = -1d;
            ActualSource = string.Empty;
            InputRouted = false;
            InputSource = default;
            InputSourceId = string.Empty;
            InputEpoch = 0;
            InputRevision = 0;
            RoutedEpoch = 0;
            RoutedRevision = 0;
        }
    }

    /// <summary>
    /// Owns one hand's fingertip targets, runs the accepted IK provider on
    /// every change, and serves the resulting 20-control proposal to the
    /// production Router through the same adapter the route tests use.
    /// Mode changes (target removed / stale) restore the original joint
    /// mode: the lab contributes nothing to unaffected finger channels.
    /// </summary>
    public sealed class FingertipTargetLab
    {
        readonly FingertipIkPoseProvider _provider;
        readonly string _side;
        readonly Func<float[]> _currentControlsProvider;
        // FK is captured in rig-root local Unity units. The provider owns the
        // conversion to its rotation-aligned SI frame used by targets/results.
        readonly Transform _frame;
        readonly Dictionary<int, Vector3> _targets = new Dictionary<int, Vector3>();
        // The solver consumes targets synchronously and does not retain this list.
        readonly List<FingertipIkTarget> _solveTargets = new List<FingertipIkTarget>(5);
        FingertipIkResult _interactiveResult;

        public FingertipTargetLab(FingertipIkPoseProvider provider, string side,
            Transform frame, Func<float[]> currentControlsProvider = null)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            if (side != "L" && side != "R")
                throw new ArgumentException("side must be L or R", nameof(side));
            // the solver's OWN frame wins (it may resolve an ancestor of
            // the rigRoot argument); a null frame is a wiring error
            _frame = (provider.SolverFrame != null ? provider.SolverFrame : frame)
                ?? throw new ArgumentNullException(nameof(frame));
            _side = side;
            _currentControlsProvider = currentControlsProvider;
        }

        public string Side => _side;
        public IReadOnlyDictionary<int, Vector3> Targets => _targets;
        /// <summary>The latest solve result. Drag updates reuse this live result;
        /// copy its values if a historical snapshot is needed.</summary>
        public FingertipIkResult LastResult { get; private set; }
        /// <summary>Latest per-target statuses. Rows are reused between solves;
        /// copy values if a historical snapshot is needed.</summary>
        public IReadOnlyList<FingertipTargetStatus> LastStatuses => _lastStatuses;
        readonly List<FingertipTargetStatus> _lastStatuses =
            new List<FingertipTargetStatus>(5);

        /// <summary>
        /// Captures a real endpoint after the sole production Driver has run.
        /// The readback is accepted only for a fingertip below this lab's rig
        /// frame and is separate from the solver's predicted result.
        /// </summary>
        public bool CaptureActualReadback(int digit, Transform actualTip,
            int frame, double timestampS,
            AuthorizedHandInputSnapshot? authorizedInput = null)
        {
            FingertipTargetStatus status = FindStatus(digit);
            if (status == null)
                return false;

            status.ClearActualReadback();
            if (actualTip == null || !actualTip.IsChildOf(_frame) || frame < 0 ||
                !IsFinite(timestampS) || timestampS < 0d ||
                !IsFinite(actualTip.position))
                return false;

            Vector3 actualPosition = actualTip.position;
            float residualM = Vector3.Distance(status.TargetPosition, actualPosition);
            if (!IsFinite(residualM))
                return false;

            status.ActualPosition = actualPosition;
            status.ActualResidualM = residualM;
            status.ActualToleranceM = _provider.ToleranceM;
            status.ActualAvailable = true;
            status.ActualReached = residualM <= status.ActualToleranceM;
            status.ActualFrame = frame;
            status.ActualTimestampS = timestampS;
            status.ActualSource = "ELENA_TRANSFORM_READBACK";

            if (authorizedInput.HasValue)
            {
                AuthorizedHandInputSnapshot input = authorizedInput.Value;
                bool routed = input.Active && input.Epoch > 0 && input.Revision > 0 &&
                    input.RoutedEpoch == input.Epoch &&
                    input.RoutedRevision == input.Revision;
                if (routed)
                {
                    status.InputRouted = true;
                    status.InputSource = input.Source;
                    status.InputSourceId = input.SourceId;
                    status.InputEpoch = input.Epoch;
                    status.InputRevision = input.Revision;
                    status.RoutedEpoch = input.RoutedEpoch;
                    status.RoutedRevision = input.RoutedRevision;
                }
            }
            return true;
        }

        FingertipTargetStatus FindStatus(int digit)
        {
            for (int i = 0; i < _lastStatuses.Count; i++)
                if (_lastStatuses[i].Digit == digit)
                    return _lastStatuses[i];
            return null;
        }

        /// <summary>Sets (or moves) one fingertip target and re-solves.
        /// Non-finite positions are refused.</summary>
        public FingertipIkResult SetTarget(int digit, Vector3 worldPosition)
        {
            return SetTargetCore(digit, worldPosition, false);
        }

        /// <summary>Moves a live drag handle without allocating solve result
        /// objects on each mouse event.</summary>
        internal void UpdateTargetFromHandle(int digit, Vector3 worldPosition)
        {
            SetTargetCore(digit, worldPosition, true);
        }

        FingertipIkResult SetTargetCore(
            int digit, Vector3 worldPosition, bool reuseInteractiveResult)
        {
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit),
                    "digit must be 0..4");
            if (!IsFinite(worldPosition))
                throw new ArgumentException(
                    "target position must be finite", nameof(worldPosition));
            _targets[digit] = worldPosition;
            return Resolve(reuseInteractiveResult);
        }

        /// <summary>
        /// r12: the WORLD position of a target `pullWorldM` metres from the
        /// digit's bind-pose tip along the chain's measured curl direction
        /// (the solver frame's -Y — the direction the curl DOFs actually
        /// move the tip, probe-verified). The chains are PLANAR curl
        /// solvers: a target off that plane stalls the DLS at the plane
        /// and is reported honestly as a typed ITERATION_LIMIT refusal,
        /// so callers that need REACHED semantics aim inside the plane
        /// (compute here, apply through the handle — the production path).
        /// </summary>
        public Vector3 CurlPlaneTargetWorld(int digit, float pullWorldM)
        {
            Vector3 curlDirWorld = _frame.TransformVector(
                new Vector3(0f, -1f, 0f)).normalized;
            Vector3 tipWorld = _provider.SolverFramePointToWorld(
                _provider.TipBindPosition(digit));
            return tipWorld + curlDirWorld * pullWorldM;
        }

        /// <summary>Clears one target. The remaining fingers re-solve; with
        /// no targets left the lab contributes nothing (the router falls
        /// back to the previous provider, preserving the joint mode).</summary>
        public void ClearTarget(int digit)
        {
            if (!_targets.Remove(digit))
                throw new ArgumentException(
                    $"no target set for digit {digit}", nameof(digit));
            Resolve(false);
        }

        /// <summary>Clears every target (reset button semantics) and
        /// re-resolves so the lab stops emitting proposals immediately.</summary>
        public void ClearAll()
        {
            _targets.Clear();
            Resolve(false);
        }

        /// <summary>
        /// Re-runs the accepted solver over the current target set and
        /// records per-target status. Returns null when no targets are set
        /// (the lab must not emit an all-zero proposal in that case).
        /// World targets convert into the provider's metric solver frame;
        /// achieved positions convert back to world for the HUD. The solver's
        /// residual stays the single source of truth for "reached".
        /// </summary>
        FingertipIkResult Resolve(bool reuseInteractiveResult)
        {
            if (_targets.Count == 0)
            {
                LastResult = null;
                _lastStatuses.Clear();
                return null;
            }
            List<FingertipIkTarget> targets = _solveTargets;
            targets.Clear();
            foreach (var kv in _targets)
            {
                // World metres -> root-rotation-aligned metric frame.
                Vector3 solverFrame = _provider.WorldToSolverFramePoint(kv.Value);
                targets.Add(new FingertipIkTarget
                { Digit = kv.Key, Position = solverFrame });
            }
            float[] currentControls = _currentControlsProvider != null
                ? _currentControlsProvider() : null;
            FingertipIkResult result;
            if (reuseInteractiveResult)
            {
                if (_interactiveResult == null)
                    _interactiveResult = new FingertipIkResult();
                result = _provider.SolveTargetsInto(
                    targets, currentControls, _interactiveResult);
            }
            else
            {
                result = _provider.SolveTargets(targets, currentControls);
            }
            LastResult = result;

            for (int i = 0; i < result.Tips.Length; i++)
            {
                var tip = result.Tips[i];
                FingertipTargetStatus status;
                if (i < _lastStatuses.Count)
                    status = _lastStatuses[i];
                else
                {
                    status = new FingertipTargetStatus();
                    _lastStatuses.Add(status);
                }
                status.Digit = tip.Digit;
                // the stored target IS the world position (r12)
                status.TargetPosition = _targets[tip.Digit];
                // achieved: metric solver frame -> world for the HUD
                status.AchievedPosition =
                    _provider.SolverFramePointToWorld(tip.AchievedPosition);
                status.ResidualM = tip.ResidualM;
                status.Reached = tip.Reached;
                status.Refusal = tip.Refusal;
                status.ClearActualReadback();
            }
            if (_lastStatuses.Count > result.Tips.Length)
                _lastStatuses.RemoveRange(
                    result.Tips.Length, _lastStatuses.Count - result.Tips.Length);
            return result;
        }

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y)
            && !float.IsInfinity(v.z);

        static bool IsFinite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);
    }

}
