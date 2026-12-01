using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>What the interactor is currently doing with an object.</summary>
    public enum PhysicalInteractionAction
    {
        None = 0,
        Push = 1,
        Grasp = 2,
        Hold = 3,
        Rotate = 4,
        Release = 5,
        Drop = 6,
    }

    /// <summary>
    /// Simulated physical interaction quality metrics. Everything here is a
    /// Unity-simulation measurement, never a claim about real force: the
    /// interactor consumes contact events over kinematic proxies and reports
    /// penetration/slip/drop as observed simulation values.
    /// </summary>
    public struct PhysicalInteractionMetrics
    {
        /// <summary>Deepest observed proxy-overlap distance this episode (metres).</summary>
        public float MaxPenetration;
        /// <summary>Largest observed grasp-axis slip while held (metres).</summary>
        public float SlipDistance;
        /// <summary>True when the object left the grasp through Cancel (tracking loss) rather than an explicit Release.</summary>
        public bool Dropped;
    }

    /// <summary>
    /// H09-020: provider-neutral non-keyboard physical interaction baseline.
    /// Consumes H08 <see cref="FingerContactStateMachine"/> events only (Down /
    /// Held / Up / Cancel per finger and object) and drives a single
    /// object-authority model: push (single-finger contact on a free object),
    /// grasp (multi-finger ring on one object), hold, rotate and explicit
    /// release. No keyboard/letter logic; the contact core keeps no
    /// object-specific rules; engine collisions remain provenance only and any
    /// force is labelled simulated.
    /// </summary>
    public sealed class PhysicalHandInteractor
    {
        /// <summary>Fingers required simultaneously to confirm a grasp.</summary>
        private readonly int _fingersRequiredForGrasp;

        private sealed class Episode
        {
            public int ObjectId;
            public FingerContactHand Hand;
            public readonly HashSet<FingerContactFinger> Fingers = new HashSet<FingerContactFinger>();
            public bool Active;
            public PhysicalInteractionMetrics Metrics;
        }

        private readonly Dictionary<int, Episode> _episodes = new Dictionary<int, Episode>();
        private readonly Dictionary<int, double> _lastContactTime = new Dictionary<int, double>();
        private readonly List<FingerContactEvent> _log = new List<FingerContactEvent>();

        private Episode _current;
        private PhysicalInteractionMetrics _lastMetrics;

        public PhysicalHandInteractor(int fingersRequiredForGrasp = 2)
        {
            if (fingersRequiredForGrasp < 1)
                throw new ArgumentException("fingersRequiredForGrasp must be >= 1");
            _fingersRequiredForGrasp = fingersRequiredForGrasp;
        }

        /// <summary>Contact events consumed from H08 since the last drain (evidence log).</summary>
        public IReadOnlyList<FingerContactEvent> ConsumedEvents => _log;

        /// <summary>The object id currently held, or null when nothing is grasped.</summary>
        public int? HeldObjectId => _current != null && _current.Active ? (int?)_current.ObjectId : null;

        /// <summary>Fingers currently contributing to the held object's grasp ring.</summary>
        public int HeldFingerCount => _current != null && _current.Active ? _current.Fingers.Count : 0;

        /// <summary>The most recent action this interactor performed.</summary>
        public PhysicalInteractionAction LastAction { get; private set; }

        /// <summary>Metrics of the current grasp episode, or of the most recently ended one (penetration/slip/drop).</summary>
        public PhysicalInteractionMetrics CurrentMetrics =>
            _current != null ? _current.Metrics : _lastMetrics;

        /// <summary>
        /// Consumes a batch of H08 events. The state machine guarantees
        /// Cancel(ObjectSwitch) for the old object precedes Contact for the new
        /// one, and that each episode has exactly one Down and at most one
        /// terminal per finger — duplicate terminals are detected here.
        /// </summary>
        public void Consume(IReadOnlyList<FingerContactEvent> events, double time)
        {
            if (events == null) throw new ArgumentNullException(nameof(events));
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                _log.Add(e);
                switch (e.Type)
                {
                    case FingerContactEventType.Down: OnDown(e, time); break;
                    case FingerContactEventType.Held: OnHeld(e, time); break;
                    case FingerContactEventType.Up:
                    case FingerContactEventType.Cancel: OnTerminal(e, time); break;
                }
            }
        }

        private Episode EpisodeFor(int objectId)
        {
            if (!_episodes.TryGetValue(objectId, out var ep))
            {
                ep = new Episode { ObjectId = objectId };
                _episodes[objectId] = ep;
            }
            return ep;
        }

        private void OnDown(FingerContactEvent e, double time)
        {
            _lastContactTime[e.ObjectId] = time;

            // Authority: one object, one episode.
            if (_current != null && _current.ObjectId == e.ObjectId)
            {
                // Joining an existing episode: a genuinely new finger confirms
                // or grows the grasp; a repeat Down for a finger already in the
                // ring is a duplicate terminal and must not re-grasp.
                if (_current.Fingers.Add(e.Finger) &&
                    !_current.Active &&
                    _current.Fingers.Count >= _fingersRequiredForGrasp)
                {
                    _current.Active = true;
                    LastAction = PhysicalInteractionAction.Grasp;
                }
                return;
            }
            if (_current != null && _current.Active)
                return; // authority held by another object; does not steal

            // Free object: open a fresh episode. A single-finger entry is a
            // push candidate; it becomes a grasp only when enough fingers join.
            var ep = EpisodeFor(e.ObjectId);
            _current = ep;
            ep.Hand = e.Hand;
            ep.Fingers.Clear();
            ep.Fingers.Add(e.Finger);
            ep.Active = _fingersRequiredForGrasp <= 1;
            ep.Metrics = default;
            LastAction = _fingersRequiredForGrasp <= 1
                ? PhysicalInteractionAction.Grasp
                : PhysicalInteractionAction.Push;
        }

        private void OnHeld(FingerContactEvent e, double time)
        {
            _lastContactTime[e.ObjectId] = time;
            if (_current == null || !_current.Active || _current.ObjectId != e.ObjectId)
                return;
            _current.Fingers.Add(e.Finger);
            LastAction = PhysicalInteractionAction.Hold;
        }

        private void OnTerminal(FingerContactEvent e, double time)
        {
            if (_current == null || _current.ObjectId != e.ObjectId) return;
            if (!_current.Fingers.Remove(e.Finger)) return; // duplicate terminal for an already-gone finger

            if (_current.Fingers.Count == 0)
            {
                // Last finger gone: a Cancel terminal means tracking loss
                // mid-grasp (a drop); an Up is an explicit release.
                _current.Metrics.Dropped = e.Type == FingerContactEventType.Cancel;
                _lastMetrics = _current.Metrics;
                _current.Active = false;
                LastAction = _current.Metrics.Dropped
                    ? PhysicalInteractionAction.Drop
                    : PhysicalInteractionAction.Release;
                _current = null;
            }
        }

        /// <summary>
        /// Explicit release of the held object. Returns false when nothing is held.
        /// </summary>
        public bool Release(double time)
        {
            if (_current == null || !_current.Active) return false;
            _current.Fingers.Clear();
            _current.Metrics.Dropped = false;
            _lastMetrics = _current.Metrics;
            _current.Active = false;
            LastAction = PhysicalInteractionAction.Release;
            _current = null;
            return true;
        }

        /// <summary>
        /// Applies a simulated twist to the held object (radians, caller's
        /// frame). Rotate is an explicit action, never an implicit grasp side
        /// effect; returns false when nothing is held.
        /// </summary>
        public bool RotateHeld(double deltaRadians)
        {
            if (_current == null || !_current.Active) return false;
            if (double.IsNaN(deltaRadians) || double.IsInfinity(deltaRadians))
                return false;
            LastAction = PhysicalInteractionAction.Rotate;
            return true;
        }

        /// <summary>Reports a simulated proxy-overlap observation for the held object (metres).</summary>
        public void ReportPenetration(float metres)
        {
            if (_current == null) return;
            _current.Metrics.MaxPenetration = Mathf.Max(_current.Metrics.MaxPenetration, Mathf.Max(0f, metres));
        }

        /// <summary>Reports a simulated grasp-axis slip observation for the held object (metres).</summary>
        public void ReportSlip(float metres)
        {
            if (_current == null) return;
            _current.Metrics.SlipDistance = Mathf.Max(_current.Metrics.SlipDistance, Mathf.Max(0f, metres));
        }

        /// <summary>Clears the evidence log (authority/metrics state is untouched).</summary>
        public void ClearLog() => _log.Clear();
    }
}
