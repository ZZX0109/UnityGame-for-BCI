// GLM-H08-110 (P0): the NON-GRASP physical response path — buttons,
// levers and piano keys respond to press/poke WITHOUT requiring grasp
// ownership. This is the smallest complete slice over the accepted
// H08-021/H08-022 contact feed (FingerContactEvent stream).
//
// r2 (review) hardening:
//   - ConsumeAuthorizedEvents PRE-VALIDATES the whole batch (object id,
//     hand filter, strictly-increasing sequence) BEFORE committing the
//     watermark — a mid-batch duplicate sequence can no longer leave a
//     half-committed state.
//   - EvaluatePress returns PER-EVENT ordered transitions: a batch that
//     contains Down then Up yields Pressed followed by Released, never
//     one collapsed enum that hides the press edge.
//   - EvaluatePressAll is the list-returning entry; EvaluatePress keeps
//     the single-transition contract for the last event only.
// No Transform writes, no grasp ownership, no fabricated success events:
// the processor only produces typed transitions for the caller to act on.
using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Interaction.NonGrasp
{
    /// <summary>Typed outcome of a press evaluation for one target.</summary>
    public enum PressPokeTransition
    {
        /// <summary>Nothing changed this evaluation.</summary>
        None = 0,
        /// <summary>The declared finger count is now pressing: fire the action.</summary>
        Pressed = 1,
        /// <summary>The press is held deeper (fingers still down, count unchanged or grown).</summary>
        Held = 2,
        /// <summary>All pressing fingers released via Up: the action releases.</summary>
        Released = 3,
        /// <summary>The press aborted via Cancel (tracking loss/switch): no release fires.</summary>
        Aborted = 4,
    }

    public sealed class PressPokeProcessor
    {
        readonly NonGraspActionTarget _target;
        readonly Dictionary<FingerContactHand, HashSet<FingerContactFinger>> _pressing =
            new Dictionary<FingerContactHand, HashSet<FingerContactFinger>>();
        bool _pressed;
        ulong _lastSequence;
        bool _hasSequence;

        public PressPokeProcessor(NonGraspActionTarget target)
        {
            _target = target ?? throw new ArgumentNullException(nameof(target));
            _pressing[FingerContactHand.Left] = new HashSet<FingerContactFinger>();
            _pressing[FingerContactHand.Right] = new HashSet<FingerContactFinger>();
        }

        public int ObjectId => _target.ObjectId;
        public bool IsPressed => _pressed;

        /// <summary>
        /// Drains the events of ONE feed batch for this target. r2: the
        /// batch is PRE-VALIDATED in full (object scope, hand filter,
        /// strictly-increasing sequence) before the watermark commits — a
        /// mid-batch error leaves NO half-committed state. Returns the
        /// consumed events in feed order.
        /// </summary>
        public IReadOnlyList<FingerContactEvent> ConsumeAuthorizedEvents(
            IReadOnlyList<FingerContactEvent> feed)
        {
            if (feed == null) throw new ArgumentNullException(nameof(feed));
            // PASS 1: validate everything first. r4 (review): validation
            // runs against a TEMPORARY watermark that advances WITH the
            // batch, so an in-batch regression like [8,7] or a duplicate
            // like [8,8] is refused even though both are above the
            // pre-batch watermark. The committed watermark only moves
            // after the whole batch proved valid (atomic rejection).
            ulong watermark = _hasSequence ? _lastSequence : 0UL;
            bool hasWatermark = _hasSequence;
            foreach (var e in feed)
            {
                if (e.ObjectId != _target.ObjectId)
                    continue; // another object's event: skipped, not validated
                if (_target.HandFilter.HasValue && e.Hand != _target.HandFilter.Value)
                    continue;
                if (hasWatermark && e.Sequence <= watermark)
                    throw new InvalidOperationException(
                        $"contact feed sequence regressed: {e.Sequence} <= {watermark}");
                watermark = e.Sequence;
                hasWatermark = true;
            }
            // PASS 2: commit — the watermark advances only after the whole
            // batch proved valid.
            var consumed = new List<FingerContactEvent>();
            foreach (var e in feed)
            {
                if (e.ObjectId != _target.ObjectId) continue;
                if (_target.HandFilter.HasValue && e.Hand != _target.HandFilter.Value) continue;
                _lastSequence = e.Sequence;
                _hasSequence = true;
                consumed.Add(e);
            }
            return consumed;
        }

        /// <summary>
        /// r2 (review): PER-EVENT ordered evaluation. A batch containing
        /// Down then Up produces [Pressed, Released] — the press edge can
        /// never be hidden by a later event in the same batch.
        /// </summary>
        public IReadOnlyList<PressPokeTransition> EvaluatePressAll(
            IReadOnlyList<FingerContactEvent> events)
        {
            if (events == null) throw new ArgumentNullException(nameof(events));
            var transitions = new List<PressPokeTransition>();
            foreach (var e in events)
            {
                var t = EvaluatePressSingle(e);
                if (t != PressPokeTransition.None || transitions.Count == 0)
                    transitions.Add(t);
            }
            if (transitions.Count == 0)
                transitions.Add(PressPokeTransition.None);
            return transitions;
        }

        /// <summary>
        /// r3 (review): per-event ordered evaluation PLUS the depth-driven
        /// simulated displacement for each event. A batch containing Down
        /// then Up produces [Pressed, Released] with the depths the contact
        /// geometry actually supported — never a constant. Result tuples
        /// pair each transition with the simulated displacement in metres
        /// (0 when the transition carries no displacement).
        /// </summary>
        public IReadOnlyList<(PressPokeTransition Transition, double DisplacementMeters)>
            EvaluatePressAllWithDepth(IReadOnlyList<FingerContactEvent> events)
        {
            if (events == null) throw new ArgumentNullException(nameof(events));
            var results = new List<(PressPokeTransition, double)>();
            foreach (var e in events)
            {
                var t = EvaluatePressSingle(e);
                double displacement = 0.0;
                if (t == PressPokeTransition.Pressed || t == PressPokeTransition.Held)
                {
                    displacement = _target.SimulatedDisplacementFromContact(
                        e.Point, ObjectTransform);
                    // The actuation fraction bounds the achievable depth for
                    // a soft button (1.0 = hard stop); value stays in
                    // [0, MaxTravelMeters] by the target's own clamping.
                    displacement = Math.Min(displacement,
                        _target.PressActuationFraction * _target.MaxTravelMeters);
                }
                if (t != PressPokeTransition.None || results.Count == 0)
                    results.Add((t, displacement));
            }
            if (results.Count == 0)
                results.Add((PressPokeTransition.None, 0.0));
            return results;
        }

        /// <summary>
        /// r3: the object transform used to project world contact points
        /// into the local press axis. Optional; null degrades to the
        /// constant actuation depth (documented fallback).
        /// </summary>
        public UnityEngine.Transform ObjectTransform { get; set; }

        /// <summary>
        /// Single-event evaluation; returns the transition for THIS event
        /// (None when nothing changed). Kept public for per-event callers.
        /// </summary>
        public PressPokeTransition EvaluatePressSingle(FingerContactEvent e)
        {
            switch (e.Type)
            {
                case FingerContactEventType.Down:
                    _pressing[e.Hand].Add(e.Finger);
                    break;
                case FingerContactEventType.Up:
                case FingerContactEventType.Cancel:
                    _pressing[e.Hand].Remove(e.Finger);
                    break;
                case FingerContactEventType.Held:
                case FingerContactEventType.Contact:
                    return _pressed ? PressPokeTransition.Held : PressPokeTransition.None;
                default:
                    throw new ArgumentOutOfRangeException(nameof(e),
                        $"unknown contact event type {e.Type}");
            }

            int count = _pressing[FingerContactHand.Left].Count
                      + _pressing[FingerContactHand.Right].Count;

            if (!_pressed && count >= _target.RequiredFingerCount)
            {
                _pressed = true;
                return PressPokeTransition.Pressed;
            }
            if (_pressed)
            {
                if (e.Type == FingerContactEventType.Cancel)
                {
                    _pressed = false;
                    _pressing[FingerContactHand.Left].Clear();
                    _pressing[FingerContactHand.Right].Clear();
                    return PressPokeTransition.Aborted;
                }
                if (count == 0)
                {
                    _pressed = false;
                    return PressPokeTransition.Released;
                }
                return PressPokeTransition.Held;
            }
            return PressPokeTransition.None;
        }

        /// <summary>
        /// Single-transition convenience over a batch: the LAST non-None
        /// transition (r1 contract preserved for existing callers).
        /// </summary>
        public PressPokeTransition EvaluatePress(IReadOnlyList<FingerContactEvent> events)
        {
            var all = EvaluatePressAll(events);
            return all[all.Count - 1];
        }

        /// <summary>
        /// Explicit release/cancel entry for callers that end the episode
        /// out-of-band (e.g. the target object was disabled). Cancelling
        /// clears all pressing fingers and — if a press was active —
        /// reports Aborted rather than fabricating a Released.
        /// </summary>
        public PressPokeTransition ReleaseOrCancel()
        {
            if (_pressed)
            {
                _pressed = false;
                _pressing[FingerContactHand.Left].Clear();
                _pressing[FingerContactHand.Right].Clear();
                return PressPokeTransition.Aborted;
            }
            return PressPokeTransition.None;
        }
    }
}
