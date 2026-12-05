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
        // r12 (review): the solver frame is the RIG-ROOT frame (the frozen
        // chain geometry is captured with InverseTransformPoint against the
        // rig root), while the lab API and HUD are WORLD-facing. Every
        // target passes through this frame boundary on the way in and out.
        readonly Transform _frame;
        readonly Dictionary<int, Vector3> _targets = new Dictionary<int, Vector3>();

        public FingertipTargetLab(FingertipIkPoseProvider provider, string side,
            Transform frame)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            if (side != "L" && side != "R")
                throw new ArgumentException("side must be L or R", nameof(side));
            // the solver's OWN frame wins (it may resolve an ancestor of
            // the rigRoot argument); a null frame is a wiring error
            _frame = (provider.SolverFrame != null ? provider.SolverFrame : frame)
                ?? throw new ArgumentNullException(nameof(frame));
            _side = side;
        }

        public string Side => _side;
        public IReadOnlyDictionary<int, Vector3> Targets => _targets;
        public FingertipIkResult LastResult { get; private set; }
        public IReadOnlyList<FingertipTargetStatus> LastStatuses => _lastStatuses;
        List<FingertipTargetStatus> _lastStatuses = new List<FingertipTargetStatus>();

        /// <summary>Sets (or moves) one fingertip target and re-solves.
        /// Non-finite positions are refused.</summary>
        public FingertipIkResult SetTarget(int digit, Vector3 worldPosition)
        {
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit),
                    "digit must be 0..4");
            if (!IsFinite(worldPosition))
                throw new ArgumentException(
                    "target position must be finite", nameof(worldPosition));
            _targets[digit] = worldPosition;
            return Resolve();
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
            Vector3 tipWorld = _frame.TransformPoint(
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
            Resolve();
        }

        /// <summary>Clears every target (reset button semantics) and
        /// re-resolves so the lab stops emitting proposals immediately.</summary>
        public void ClearAll()
        {
            _targets.Clear();
            Resolve();
        }

        /// <summary>
        /// Re-runs the accepted solver over the current target set and
        /// records per-target status. Returns null when no targets are set
        /// (the lab must not emit an all-zero proposal in that case).
        /// r12: world targets are converted INTO the solver's rig-root
        /// frame on the way in, and the achieved positions convert BACK to
        /// world for the status/HUD — the solver's own residual stays the
        /// single source of truth for "reached".
        /// </summary>
        FingertipIkResult Resolve()
        {
            if (_targets.Count == 0)
            {
                LastResult = null;
                _lastStatuses = new List<FingertipTargetStatus>();
                return null;
            }
            var targets = new List<FingertipIkTarget>();
            foreach (var kv in _targets)
            {
                // world -> rig-root frame (the solver's target frame)
                Vector3 solverFrame = _frame.InverseTransformPoint(kv.Value);
                targets.Add(new FingertipIkTarget
                { Digit = kv.Key, Position = solverFrame });
            }
            var result = _provider.SolveTargets(targets, null);
            LastResult = result;

            _lastStatuses = new List<FingertipTargetStatus>();
            for (int i = 0; i < result.Tips.Length; i++)
            {
                var tip = result.Tips[i];
                _lastStatuses.Add(new FingertipTargetStatus
                {
                    Digit = tip.Digit,
                    // the stored target IS the world position (r12)
                    TargetPosition = _targets[tip.Digit],
                    // achieved: rig-root frame -> world for the HUD
                    AchievedPosition = _frame.TransformPoint(tip.AchievedPosition),
                    ResidualM = tip.ResidualM,
                    Reached = tip.Reached,
                    Refusal = tip.Refusal,
                });
            }
            return result;
        }

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y)
            && !float.IsInfinity(v.z);
    }

    /// <summary>
    /// Draggable target handle: dragging (editor drag, mouse drag, or an
    /// interaction layer) applies each position to the owning lab. The
    /// handle survives a scene reopen by RE-RESOLVING its lab lazily from
    /// the owning bridge through the serialized side/digit identity.
    /// </summary>
    public class FingertipTargetHandle : MonoBehaviour
    {
        /// <summary>"L" or "R" — which side lab owns this handle.</summary>
        [SerializeField] public string Side;
        /// <summary>0..4 finger digit.</summary>
        [SerializeField] public int Digit;

        Vector3 _dragOffset;
        bool _dragging;

        FingertipTargetLab ResolveLab()
        {
            var bridge = GetComponentInParent<FingertipTargetLabBridge>();
            return bridge != null ? bridge.GetLab(Side) : null;
        }

        void OnMouseDrag()
        {
            if (!_dragging)
            {
                _dragging = true;
                var lab = ResolveLab();
                if (lab != null && lab.Targets.ContainsKey(Digit))
                {
                    Vector3 current = lab.Targets[Digit];
                    _dragOffset = current - Camera.main.transform.position;
                }
            }
            if (_dragging)
            {
                var cam = Camera.main;
                if (cam == null) return;
                float distance = Vector3.Distance(transform.position, cam.transform.position);
                Vector3 position = cam.ScreenToWorldPoint(new Vector3(
                    Input.mousePosition.x, Input.mousePosition.y, distance));
                ApplyPosition(position);
            }
        }

        void OnMouseUp()
        {
            _dragging = false;
        }

        /// <summary>Applied by the editor drag or an interaction layer.</summary>
        public void ApplyPosition(Vector3 worldPosition)
        {
            ResolveLab()?.SetTarget(Digit, worldPosition);
        }

        /// <summary>Target release: the digit loses its target and the
        /// remaining fingers re-solve independently.</summary>
        public void Release()
        {
            ResolveLab()?.ClearTarget(Digit);
        }
    }
}
