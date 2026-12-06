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
        public float SolverResidualM;
        public bool Reached;
        public string Refusal;
    }

    /// <summary>
    /// Accepted manual target input. The target event and the IK-produced
    /// control proposal are separate provenance stages; this snapshot keeps
    /// the raw user target identity and ordering available to a recorder.
    /// </summary>
    public struct FingertipTargetInputSample
    {
        public string SourceId { get; private set; }
        public string SourceCategory { get; private set; }
        public string AuthorizationScope { get; private set; }
        public SeatedHandSide Hand { get; private set; }
        public int Digit { get; private set; }
        public Vector3 WorldPositionM { get; private set; }
        public bool Active { get; private set; }
        public long Epoch { get; private set; }
        public long Revision { get; private set; }
        public double TimestampSeconds { get; private set; }

        public FingertipTargetInputSample(string sourceId, string sourceCategory,
            string authorizationScope, SeatedHandSide hand, int digit,
            Vector3 worldPositionM, bool active, long epoch, long revision,
            double timestampSeconds)
        {
            SourceId = sourceId;
            SourceCategory = sourceCategory;
            AuthorizationScope = authorizationScope;
            Hand = hand;
            Digit = digit;
            WorldPositionM = worldPositionM;
            Active = active;
            Epoch = epoch;
            Revision = revision;
            TimestampSeconds = timestampSeconds;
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
        readonly HandRigDriver _driver;
        readonly Transform[] _distalBones;
        readonly Transform[] _tipBones;
        // r12 (review): the solver frame is the RIG-ROOT frame (the frozen
        // chain geometry is captured with InverseTransformPoint against the
        // rig root), while the lab API and HUD are WORLD-facing. Every
        // target passes through this frame boundary on the way in and out.
        readonly Transform _frame;
        readonly Dictionary<int, Vector3> _targets = new Dictionary<int, Vector3>();
        readonly Dictionary<int, FingertipTargetInputSample> _latestTargetInputs =
            new Dictionary<int, FingertipTargetInputSample>();
        float[] _lastSuccessfulControls20;
        // Each draggable fingertip is its own manual source stream. Keep
        // its ordering state independent even though TargetRevision is also
        // exposed as a convenient hand-wide accepted-event counter.
        readonly long[] _sourceRevisions = new long[5];
        readonly double[] _lastSourceTimestamps = new double[5];
        const string ManualTargetCategory = "manual";
        const string ManualTargetAuthorizationScope = "scene-local-manual-control";
        const double MaximumTargetInputAgeSeconds = 0.5;
        const double MaximumFutureSkewSeconds = 0.05;
        long _targetEpoch = 1;
        long _targetRevision;
        long _inferenceRevision;
        long _inferenceEpoch;
        double _inferenceTimestamp = double.NegativeInfinity;
        const float ActualTipToleranceM = 0.01f;

        /// <summary>
        /// Solver-only overload for deterministic diagnostics that have no
        /// live rig endpoint. Bridge/scene control must use the live-rig
        /// overload so proposals preserve the driver's current channels.
        /// </summary>
        public FingertipTargetLab(FingertipIkPoseProvider provider, string side,
            Transform frame) : this(provider, side, frame, null, null, null)
        {
        }

        public FingertipTargetLab(FingertipIkPoseProvider provider, string side,
            Transform frame, HandRigDriver driver, Transform[] distalBones,
            Transform[] tipBones)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            if (side != "L" && side != "R")
                throw new ArgumentException("side must be L or R", nameof(side));
            // the solver's OWN frame wins (it may resolve an ancestor of
            // the rigRoot argument); a null frame is a wiring error
            _frame = (provider.SolverFrame != null ? provider.SolverFrame : frame)
                ?? throw new ArgumentNullException(nameof(frame));
            _driver = driver;
            if (_driver)
            {
                if (distalBones == null || distalBones.Length != 5 ||
                    tipBones == null || tipBones.Length != 5)
                    throw new ArgumentException("five distal bones and actual tip bones are required");
                for (int digit = 0; digit < 5; digit++)
                    if (distalBones[digit] == null || tipBones[digit] == null)
                        throw new ArgumentException("all five distal and fingertip transforms must resolve");
                _distalBones = (Transform[])distalBones.Clone();
                _tipBones = (Transform[])tipBones.Clone();
            }
            else if (distalBones != null || tipBones != null)
            {
                throw new ArgumentException(
                    "a live driver is required when live bone transforms are supplied");
            }
            _side = side;
            for (int digit = 0; digit < 5; digit++)
                _lastSourceTimestamps[digit] = double.NegativeInfinity;
        }

        public string Side => _side;
        public IReadOnlyDictionary<int, Vector3> Targets => _targets;
        public IReadOnlyDictionary<int, FingertipTargetInputSample> LatestTargetInputs =>
            _latestTargetInputs;
        public string TargetInputSourceCategory => ManualTargetCategory;
        public string TargetInputAuthorizationScope => ManualTargetAuthorizationScope;
        public string InferenceSourceCategory => "inferred";
        public string InferenceSourceId => "fingertip-ik-" + _side;
        public string InferenceAuthorizationScope => "router-registered-ik-proposal";
        public long TargetEpoch => _targetEpoch;
        public long TargetRevision => _targetRevision;
        public long InferenceRevision => _inferenceRevision;
        public double InferenceTimestampSeconds => _inferenceTimestamp;
        public long InferenceEpoch => _inferenceEpoch;
        public event Action<FingertipTargetInputSample> TargetInputChanged;
        public FingertipIkResult LastResult { get; private set; }
        public IReadOnlyList<FingertipTargetStatus> LastStatuses => _lastStatuses;
        List<FingertipTargetStatus> _lastStatuses = new List<FingertipTargetStatus>();

        /// <summary>Sets (or moves) one fingertip target and re-solves.
        /// Non-finite positions are refused.</summary>
        public FingertipIkResult SetTarget(int digit, Vector3 worldPosition)
        {
            var input = CreateLocalTargetInput(digit, worldPosition, active: true);
            if (!TryApplyTargetInput(input, out var refusal))
                throw new ArgumentException(refusal, nameof(worldPosition));
            return LastResult;
        }

        /// <summary>
        /// Validates a timestamped manual target sample before changing any
        /// target or solver state. Repeated revisions, old epochs, stale
        /// samples, invalid source identity and non-finite positions are
        /// refused atomically.
        /// </summary>
        public bool TryApplyTargetInput(FingertipTargetInputSample input,
            out string refusal)
        {
            refusal = null;
            if (input.Digit < 0 || input.Digit > 4)
            {
                refusal = "digit-out-of-range";
                return false;
            }
            if (input.Hand != (_side == "L"
                    ? SeatedHandSide.Left : SeatedHandSide.Right) ||
                input.SourceId != TargetSourceId(input.Digit) ||
                input.SourceCategory != ManualTargetCategory ||
                input.AuthorizationScope != ManualTargetAuthorizationScope)
            {
                refusal = "source-identity-or-authorization-mismatch";
                return false;
            }
            if (input.Epoch != _targetEpoch)
            {
                refusal = "stale-or-unrecognized-epoch";
                return false;
            }
            if (input.Revision <= _sourceRevisions[input.Digit])
            {
                refusal = "duplicate-or-out-of-order-revision";
                return false;
            }
            if (double.IsNaN(input.TimestampSeconds) ||
                double.IsInfinity(input.TimestampSeconds))
            {
                refusal = "invalid-timestamp";
                return false;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (input.TimestampSeconds > now + MaximumFutureSkewSeconds)
            {
                refusal = "future-timestamp";
                return false;
            }
            if (now - input.TimestampSeconds > MaximumTargetInputAgeSeconds)
            {
                refusal = "stale-target-input";
                return false;
            }
            if (input.TimestampSeconds <= _lastSourceTimestamps[input.Digit])
            {
                refusal = "out-of-order-timestamp";
                return false;
            }
            if (!IsFinite(input.WorldPositionM))
            {
                refusal = "non-finite-target";
                return false;
            }
            float[] currentControls = null;
            if (input.Active && !TryReadCurrentControls(out currentControls))
            {
                refusal = "accepted-control-state-unavailable";
                return false;
            }

            if (input.Active)
                _targets[input.Digit] = input.WorldPositionM;
            else
                _targets.Remove(input.Digit);
            _sourceRevisions[input.Digit] = input.Revision;
            _lastSourceTimestamps[input.Digit] = input.TimestampSeconds;
            _targetRevision++;
            _latestTargetInputs[input.Digit] = input;
            Resolve(currentControls);
            try
            {
                TargetInputChanged?.Invoke(input);
            }
            catch (Exception e)
            {
                // A recorder callback must not unwind an already accepted
                // target or interrupt the Router's single-writer path.
                Debug.LogException(e);
            }
            return true;
        }

        /// <summary>
        /// Returns a target pulled toward finger flexion. Native rigs sample
        /// their calibrated forward-kinematics path so probe targets lie on
        /// the reachable pose manifold; the legacy solver retains its
        /// measured -Y direction.
        /// </summary>
        public Vector3 CurlPlaneTargetWorld(int digit, float pullWorldM)
        {
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit));
            TryReadCurrentControls(out var currentControls);
            Vector3 endOffsetWorld = _tipBones != null
                ? _tipBones[digit].position - _distalBones[digit].position
                : Vector3.zero;
            if (_provider.UsesNativeProfileControlSpace)
            {
                Vector3 startWorld = _frame.TransformPoint(
                    _provider.PredictedFlexTipPositionRoot(
                        digit, currentControls, 0f));
                if (pullWorldM <= 0f) return startWorld + endOffsetWorld;

                Vector3 fullyFlexedWorld = _frame.TransformPoint(
                    _provider.PredictedFlexTipPositionRoot(
                        digit, currentControls, 1f));
                float fullDistance = Vector3.Distance(startWorld, fullyFlexedWorld);
                if (fullDistance <= pullWorldM) return fullyFlexedWorld + endOffsetWorld;

                float low = 0f, high = 1f;
                for (int i = 0; i < 28; i++)
                {
                    float blend = (low + high) * 0.5f;
                    Vector3 candidate = _frame.TransformPoint(
                        _provider.PredictedFlexTipPositionRoot(
                            digit, currentControls, blend));
                    if (Vector3.Distance(startWorld, candidate) < pullWorldM)
                        low = blend;
                    else
                        high = blend;
                }
                Vector3 pulledDistalWorld = _frame.TransformPoint(
                    _provider.PredictedFlexTipPositionRoot(
                        digit, currentControls, (low + high) * 0.5f));
                return pulledDistalWorld + endOffsetWorld;
            }

            Vector3 curlDirWorld = _frame.TransformVector(
                _provider.CurlDirectionRoot(digit, currentControls)).normalized;
            Vector3 tipWorld = _tipBones != null
                ? _tipBones[digit].position
                : _frame.TransformPoint(_provider.TipBindPosition(digit));
            return tipWorld + curlDirWorld * pullWorldM;
        }

        /// <summary>Clears one target. The remaining fingers re-solve; with
        /// no targets left the lab contributes nothing (the router falls
        /// back to the previous provider, preserving the joint mode).</summary>
        public void ClearTarget(int digit)
        {
            if (!_targets.TryGetValue(digit, out var previousPosition))
                throw new ArgumentException(
                    $"no target set for digit {digit}", nameof(digit));
            var input = CreateLocalTargetInput(digit, previousPosition, active: false);
            if (!TryApplyTargetInput(input, out var refusal))
                throw new InvalidOperationException(refusal);
        }

        /// <summary>Clears every target (reset button semantics) and
        /// re-resolves so the lab stops emitting proposals immediately.</summary>
        public void ClearAll()
        {
            var activeDigits = new List<int>(_targets.Keys);
            foreach (int digit in activeDigits)
            {
                Vector3 previousPosition = _targets[digit];
                var input = CreateLocalTargetInput(digit, previousPosition, active: false);
                if (!TryApplyTargetInput(input, out var refusal))
                    throw new InvalidOperationException(refusal);
            }
            // A reset starts a new target epoch. Revisions and timestamps
            // stay globally monotonic so late events from the old epoch can
            // be identified instead of being mistaken for fresh input.
            _targetEpoch++;
            _targets.Clear();
            Resolve(null);
        }

        /// <summary>
        /// Called by the production Router while polling this provider. It
        /// re-solves from the current single-writer controls and compensates
        /// the accepted bone-origin IK target by the live distal-bone-to-tip
        /// vector. The UI target therefore refers to the real rig tip node.
        /// A refused/nonconverged solve contributes no controls to the Router.
        /// </summary>
        public float[] GetPoseProposal()
        {
            if (_targets.Count == 0)
            {
                Resolve(null);
                return null;
            }
            if (!_driver)
            {
                MarkUnavailableControlState();
                return null;
            }
            if (!TryReadCurrentControls(out var currentControls))
            {
                MarkUnavailableControlState();
                return null;
            }
            var result = Resolve(currentControls);
            return result != null && result.AllReached ? result.Controls : null;
        }

        /// <summary>Refreshes visible residuals from the actual scene tip transforms.</summary>
        public void RefreshObservedStatus()
        {
            if (_tipBones == null) return;
            foreach (var status in _lastStatuses)
            {
                if (status.Digit < 0 || status.Digit >= _tipBones.Length ||
                    _tipBones[status.Digit] == null) continue;
                status.AchievedPosition = _tipBones[status.Digit].position;
                status.ResidualM = Vector3.Distance(
                    status.TargetPosition, status.AchievedPosition);
                status.Reached = status.ResidualM <= ActualTipToleranceM &&
                                 string.IsNullOrEmpty(status.Refusal);
                if (string.IsNullOrEmpty(status.Refusal) && !status.Reached)
                    status.Refusal = "ACTUAL_TIP_RESIDUAL";
                else if (status.Refusal == "ACTUAL_TIP_RESIDUAL" && status.Reached)
                    status.Refusal = null;
            }
        }

        FingertipTargetInputSample CreateLocalTargetInput(
            int digit, Vector3 worldPosition, bool active)
        {
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit),
                    "digit must be 0..4");
            if (!IsFinite(worldPosition))
                throw new ArgumentException(
                    "target position must be finite", nameof(worldPosition));
            double timestamp = Time.realtimeSinceStartupAsDouble;
            if (!(timestamp > _lastSourceTimestamps[digit]))
                timestamp = _lastSourceTimestamps[digit] + 1e-6;
            return new FingertipTargetInputSample(
                TargetSourceId(digit),
                ManualTargetCategory,
                ManualTargetAuthorizationScope,
                _side == "L" ? SeatedHandSide.Left : SeatedHandSide.Right,
                digit, worldPosition, active, _targetEpoch,
                _sourceRevisions[digit] + 1,
                timestamp);
        }

        string TargetSourceId(int digit) =>
            "fingertip-target-manual-" + _side + "-" + DigitName(digit);

        public bool TryGetLatestTargetInput(int digit,
            out FingertipTargetInputSample input)
        {
            return _latestTargetInputs.TryGetValue(digit, out input);
        }

        static string DigitName(int digit)
        {
            switch (digit)
            {
                case 0: return "thumb";
                case 1: return "index";
                case 2: return "middle";
                case 3: return "ring";
                case 4: return "little";
                default: return digit.ToString();
            }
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
        FingertipIkResult Resolve(float[] currentControls)
        {
            if (_targets.Count == 0)
            {
                LastResult = null;
                _lastSuccessfulControls20 = null;
                _lastStatuses = new List<FingertipTargetStatus>();
                return null;
            }
            var targets = new List<FingertipIkTarget>();
            foreach (var kv in _targets)
            {
                // The accepted IK provider solves the distal bone origin.
                // Shift the actual tip goal by the current end-node offset;
                // polling this provider each Router frame closes that offset
                // as the distal chain rotates.
                int digit = kv.Key;
                Vector3 solverGoalWorld = kv.Value;
                if (_tipBones != null)
                {
                    Vector3 endOffsetWorld = _tipBones[digit].position -
                                             _distalBones[digit].position;
                    solverGoalWorld -= endOffsetWorld;
                }
                Vector3 solverFrame = _frame.InverseTransformPoint(solverGoalWorld);
                targets.Add(new FingertipIkTarget
                { Digit = kv.Key, Position = solverFrame });
            }
            if (currentControls == null && !TryReadCurrentControls(out currentControls))
            {
                MarkUnavailableControlState();
                return null;
            }
            var result = _provider.SolveTargets(
                targets, currentControls, _lastSuccessfulControls20);
            if (result.AllReached)
                _lastSuccessfulControls20 = result.Controls;
            LastResult = result;
            _inferenceRevision++;
            _inferenceEpoch = _targetEpoch;
            double now = Time.realtimeSinceStartupAsDouble;
            _inferenceTimestamp = now > _inferenceTimestamp
                ? now : _inferenceTimestamp + 1e-6;

            _lastStatuses = new List<FingertipTargetStatus>();
            for (int i = 0; i < result.Tips.Length; i++)
            {
                var tip = result.Tips[i];
                _lastStatuses.Add(new FingertipTargetStatus
                {
                    Digit = tip.Digit,
                    // The UI target is the real end-marker world position.
                    TargetPosition = _targets[tip.Digit],
                    AchievedPosition = _tipBones != null
                        ? _tipBones[tip.Digit].position
                        : _frame.TransformPoint(tip.AchievedPosition),
                    ResidualM = _tipBones != null
                        ? Vector3.Distance(_targets[tip.Digit],
                            _tipBones[tip.Digit].position)
                        : tip.ResidualM,
                    SolverResidualM = tip.ResidualM,
                    Reached = tip.Reached && (_tipBones == null || Vector3.Distance(
                        _targets[tip.Digit], _tipBones[tip.Digit].position) <= ActualTipToleranceM),
                    Refusal = tip.Refusal,
                });
            }
            RefreshObservedStatus();
            return result;
        }

        bool TryReadCurrentControls(out float[] controls)
        {
            controls = null;
            if (!_driver)
            {
                // Solver-only diagnostic calls have no scene writer; a rest
                // baseline makes their FK result deterministic. GetPoseProposal
                // explicitly refuses to route this synthetic pose.
                controls = new float[20];
                return true;
            }
            var current = _driver.LastControls;
            if (current == null || current.Length != 20) return false;
            var copy = (float[])current.Clone();
            for (int i = 0; i < copy.Length; i++)
                if (float.IsNaN(copy[i]) || float.IsInfinity(copy[i]) ||
                    copy[i] < 0f || copy[i] > 1f)
                    return false;
            controls = copy;
            return true;
        }

        void MarkUnavailableControlState()
        {
            LastResult = null;
            _lastStatuses = new List<FingertipTargetStatus>();
            foreach (var target in _targets)
                _lastStatuses.Add(new FingertipTargetStatus
                {
                    Digit = target.Key,
                    TargetPosition = target.Value,
                    AchievedPosition = _tipBones != null
                        ? _tipBones[target.Key].position
                        : _frame.TransformPoint(_provider.TipBindPosition(target.Key)),
                    ResidualM = _tipBones != null
                        ? Vector3.Distance(target.Value, _tipBones[target.Key].position)
                        : Vector3.Distance(target.Value,
                            _frame.TransformPoint(_provider.TipBindPosition(target.Key))),
                    Reached = false,
                    Refusal = "ACCEPTED_CONTROL_STATE_UNAVAILABLE",
                });
        }

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y)
            && !float.IsInfinity(v.z);
    }

}
