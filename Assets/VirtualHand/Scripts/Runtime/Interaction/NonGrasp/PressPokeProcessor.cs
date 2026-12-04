// GLM-H08-110 (P0): the NON-GRASP physical response path — buttons,
// levers and piano keys respond to press/poke WITHOUT requiring grasp
// ownership. This is the smallest complete slice over the accepted
// H08-021/H08-022 contact feed (FingerContactEvent stream).
//
// Why it exists: until now the only physical response was the grasp
// executor, which requires forming a grasp ownership first. A button
// does not want to be held — it wants a PRESS edge. This slice turns
// the confirmed Down/Held/Up/Cancel contact stream of the accepted
// state machine into a typed press evaluation:
//   - ConsumeAuthorizedEvents: drains events for ONE declared target
//     object id, skipping events whose object id differs (a button must
//     never be triggered by a touch on another object).
//   - EvaluatePress: the press Depth model — a press starts on the first
//     Down, deepens while ≥1 finger keeps the target Held, and is
//     achieved when the declared finger count presses simultaneously
//     (e.g. piano key = 1, lever = 1, two-hand button = 2).
//   - ReleaseOrCancel: Up ends a press normally; Cancel (tracking lost,
//     object switch) aborts the press WITHOUT emitting a release action —
//     a button that loses tracking mid-press must not fire.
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

        public PressPokeProcessor(NonGraspActionTarget target)
        {
            _target = target ?? throw new ArgumentNullException(nameof(target));
            _pressing[FingerContactHand.Left] = new HashSet<FingerContactFinger>();
            _pressing[FingerContactHand.Right] = new HashSet<FingerContactFinger>();
        }

        public int ObjectId => _target.ObjectId;
        public bool IsPressed => _pressed;

        /// <summary>
        /// Drains the events of ONE feed batch for this target: only events
        /// whose object id matches the target are consumed (a button is
        /// never triggered by a touch on another object), the hand filter
        /// applies when declared, and replays are refused by the global
        /// monotonic sequence. Returns the consumed events in feed order.
        /// </summary>
        public IReadOnlyList<FingerContactEvent> ConsumeAuthorizedEvents(
            IReadOnlyList<FingerContactEvent> feed)
        {
            if (feed == null) throw new ArgumentNullException(nameof(feed));
            var consumed = new List<FingerContactEvent>();
            foreach (var e in feed)
            {
                if (e.ObjectId != _target.ObjectId)
                    continue; // another object's event: not ours to consume
                if (_target.HandFilter.HasValue && e.Hand != _target.HandFilter.Value)
                    continue;
                if (e.Sequence <= _lastSequence)
                    throw new InvalidOperationException(
                        $"contact feed sequence regressed: {e.Sequence} <= {_lastSequence}");
                _lastSequence = e.Sequence;
                consumed.Add(e);
            }
            return consumed;
        }

        /// <summary>
        /// Evaluates the consumed events into press transitions. The press
        /// achieves (Pressed) exactly when the pressing finger count reaches
        /// the declared requirement; it releases only through Up paths.
        /// </summary>
        public PressPokeTransition EvaluatePress(IReadOnlyList<FingerContactEvent> events)
        {
            if (events == null) throw new ArgumentNullException(nameof(events));
            var transition = PressPokeTransition.None;
            foreach (var e in events)
            {
                switch (e.Type)
                {
                    case FingerContactEventType.Down:
                        _pressing[e.Hand].Add(e.Finger);
                        break;
                    case FingerContactEventType.Up:
                        _pressing[e.Hand].Remove(e.Finger);
                        break;
                    case FingerContactEventType.Cancel:
                        _pressing[e.Hand].Remove(e.Finger);
                        break;
                    case FingerContactEventType.Held:
                    case FingerContactEventType.Contact:
                        break; // continuation/notice: no press-count change
                    default:
                        throw new ArgumentOutOfRangeException(nameof(events),
                            $"unknown contact event type {e.Type}");
                }

                int count = _pressing[FingerContactHand.Left].Count
                          + _pressing[FingerContactHand.Right].Count;

                if (!_pressed && count >= _target.RequiredFingerCount)
                {
                    _pressed = true;
                    transition = PressPokeTransition.Pressed;
                }
                else if (_pressed)
                {
                    if (e.Type == FingerContactEventType.Cancel)
                    {
                        _pressed = false;
                        _pressing[FingerContactHand.Left].Clear();
                        _pressing[FingerContactHand.Right].Clear();
                        transition = PressPokeTransition.Aborted;
                    }
                    else if (count == 0)
                    {
                        _pressed = false;
                        transition = PressPokeTransition.Released;
                    }
                    else if (transition == PressPokeTransition.None)
                    {
                        transition = PressPokeTransition.Held;
                    }
                }
            }
            return transition;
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
