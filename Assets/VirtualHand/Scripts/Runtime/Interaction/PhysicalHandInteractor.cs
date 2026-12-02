using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction.Grasp;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>
    /// Simulated physical interaction quality metrics. Everything here is a
    /// Unity-simulation measurement, never a claim about real force: values
    /// are observations reported by the caller over the scene.
    /// </summary>
    public struct PhysicalInteractionMetrics
    {
        /// <summary>Deepest observed proxy-overlap distance this episode (metres).</summary>
        public float MaxPenetration;
        /// <summary>Largest observed grasp-axis slip while held (metres).</summary>
        public float SlipDistance;
        /// <summary>True when the episode ended through Cancel (tracking loss) rather than a release.</summary>
        public bool Dropped;
    }

    /// <summary>One non-keyboard physical-interaction accounting line.</summary>
    public struct PhysicalInteractionLogEntry
    {
        public double Time;
        public int ObjectId;
        public GraspTransitionType Transition;
        public GraspTransitionReason Reason;
        public FingerContactHand Hand;
        /// <summary>Participating fingers reported by the coordinator transition.</summary>
        public int FingerCount;
    }

    /// <summary>
    /// H09-020 (rework r2): NON-OWNING physical interaction metrics for the
    /// non-keyboard baseline.
    ///
    /// Grasp/hold authority is owned by the accepted
    /// <see cref="BimanualGraspCoordinator"/>; this class owns NO episode
    /// ledger and performs NO release/held-object mutation of its own. It is
    /// a software preview/metrics layer that consumes the coordinator's
    /// authorized <see cref="GraspTransition"/> stream and the caller's
    /// simulated observations (penetration/slip), and produces the
    /// non-keyboard accounting traces (push/grasp/hold/rotate/release/drop
    /// evidence logs) the task spec asks for.
    ///
    /// Zero ghost terminals follow from the ownership: every logged terminal
    /// is a coordinator transition, never an invention of this layer.
    /// </summary>
    public sealed class PhysicalHandInteractor
    {
        private readonly Dictionary<int, PhysicalInteractionMetrics> _open =
            new Dictionary<int, PhysicalInteractionMetrics>();

        private readonly List<PhysicalInteractionLogEntry> _log = new List<PhysicalInteractionLogEntry>();
        /// <summary>Rework r3: terminal metric snapshots keyed by TransitionSequence.</summary>
        private readonly Dictionary<ulong, PhysicalInteractionMetrics> _terminal =
            new Dictionary<ulong, PhysicalInteractionMetrics>();

        /// <summary>Accounting log (one line per consumed transition or observation).</summary>
        public IReadOnlyList<PhysicalInteractionLogEntry> Log => _log;

        /// <summary>Metrics of an open episode on the object, or default.</summary>
        public PhysicalInteractionMetrics MetricsOf(int objectId) =>
            _open.TryGetValue(objectId, out var m) ? m : default;

        /// <summary>True when the coordinator-grasped object still has an open metrics episode.</summary>
        public bool IsOpen(int objectId) => _open.ContainsKey(objectId);

        /// <summary>
        /// Terminal diagnostic snapshot keyed by the AUTHORITATIVE transition
        /// identity (<see cref="GraspTransition.TransitionSequence"/>): the
        /// numeric peaks (penetration/slip) and the terminal Dropped result
        /// stay recoverable after the episode closes (rework r3).
        /// </summary>
        public PhysicalInteractionMetrics TerminalMetricsOf(ulong transitionSequence) =>
            _terminal.TryGetValue(transitionSequence, out var m) ? m : default;

        /// <summary>True when the given authorized transition has a terminal snapshot.</summary>
        public bool HasTerminalSnapshot(ulong transitionSequence) => _terminal.ContainsKey(transitionSequence);

        /// <summary>
        /// Consumes a batch of authorized coordinator transitions. The
        /// coordinator decides grasp authority; this layer only opens metric
        /// episodes, accumulates observations and closes them with the
        /// transition's own terminal reason (Cancel => dropped).
        /// </summary>
        public void Consume(IReadOnlyList<GraspTransition> transitions, double time)
        {
            if (transitions == null) throw new ArgumentNullException(nameof(transitions));
            foreach (var t in transitions)
            {
                switch (t.Type)
                {
                    case GraspTransitionType.GraspAcquired:
                        _open[t.ObjectId] = default;
                        _log.Add(Entry(t, "grasped", time));
                        break;

                    case GraspTransitionType.GraspReleased:
                        if (_open.TryGetValue(t.ObjectId, out var released))
                        {
                            released.Dropped = false;
                            _terminal[t.TransitionSequence] = released;
                            _log.Add(Entry(t, released.MaxPenetration > 0f || released.SlipDistance > 0f
                                ? "released_with_metrics" : "released", time));
                        }
                        _open.Remove(t.ObjectId);
                        break;

                    case GraspTransitionType.GraspCancelled:
                        if (_open.TryGetValue(t.ObjectId, out var cancelled))
                        {
                            cancelled.Dropped = true;
                            _terminal[t.TransitionSequence] = cancelled;
                            _log.Add(Entry(t, "dropped", time));
                        }
                        _open.Remove(t.ObjectId);
                        break;

                    case GraspTransitionType.GraspMaintained:
                        if (_open.ContainsKey(t.ObjectId))
                            _log.Add(Entry(t, "held", time));
                        break;
                }
            }
        }

        private static PhysicalInteractionLogEntry Entry(in GraspTransition t, string reason, double time) =>
            new PhysicalInteractionLogEntry
            {
                Time = time,
                ObjectId = t.ObjectId,
                Transition = t.Type,
                Reason = t.Reason,
                Hand = t.HasOwner ? t.OwnerHand : (t.ReceiverHand ?? t.OwnerHand),
                FingerCount = t.ParticipatingFingers?.Length ?? 0,
            };

        /// <summary>Reports a simulated proxy-overlap observation (metres) for an open episode.</summary>
        public bool ReportPenetration(int objectId, float metres)
        {
            if (!_open.TryGetValue(objectId, out var m)) return false;
            if (float.IsNaN(metres) || float.IsInfinity(metres)) return false;
            m.MaxPenetration = Mathf.Max(m.MaxPenetration, Mathf.Max(0f, metres));
            _open[objectId] = m;
            return true;
        }

        /// <summary>Reports a simulated grasp-axis slip observation (metres) for an open episode.</summary>
        public bool ReportSlip(int objectId, float metres)
        {
            if (!_open.TryGetValue(objectId, out var m)) return false;
            if (float.IsNaN(metres) || float.IsInfinity(metres)) return false;
            m.SlipDistance = Mathf.Max(m.SlipDistance, Mathf.Max(0f, metres));
            _open[objectId] = m;
            return true;
        }

        /// <summary>Clears the accounting log (metrics/episode state untouched).</summary>
        public void ClearLog() => _log.Clear();
    }
}
