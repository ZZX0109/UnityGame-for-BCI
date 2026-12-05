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
        readonly Dictionary<int, Vector3> _targets = new Dictionary<int, Vector3>();

        public FingertipTargetLab(FingertipIkPoseProvider provider, string side)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            if (side != "L" && side != "R")
                throw new ArgumentException("side must be L or R", nameof(side));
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
                targets.Add(new FingertipIkTarget
                { Digit = kv.Key, Position = kv.Value });
            var result = _provider.SolveTargets(targets, null);
            LastResult = result;

            _lastStatuses = new List<FingertipTargetStatus>();
            for (int i = 0; i < result.Tips.Length; i++)
            {
                var tip = result.Tips[i];
                _lastStatuses.Add(new FingertipTargetStatus
                {
                    Digit = tip.Digit,
                    TargetPosition = targets[i].Position,
                    AchievedPosition = tip.AchievedPosition,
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
