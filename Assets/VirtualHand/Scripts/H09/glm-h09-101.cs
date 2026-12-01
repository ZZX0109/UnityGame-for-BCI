using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Interaction.Grasp
{
    /// <summary>
    /// Grasp shape recognised by <see cref="GLMH09101Runtime"/>. Extends the
    /// coordinator's three contact-set modes with the scenario-level shapes
    /// the v112 extension asks for: lateral pinch and hook, plus the
    /// cylinder/sphere distinction that comes from the fixture geometry.
    /// </summary>
    public enum GraspShape
    {
        /// <summary>Thumb + Index pad-to-pad.</summary>
        Pinch = 0,
        /// <summary>Thumb against the lateral side of the index (fixture-declared).</summary>
        LateralPinch = 1,
        /// <summary>Thumb + Index + Middle.</summary>
        Tripod = 2,
        /// <summary>Whole-hand wrap around a cylindrical fixture.</summary>
        PowerCylinder = 3,
        /// <summary>Whole-hand wrap around a spherical fixture.</summary>
        PowerSphere = 4,
        /// <summary>Fingers-only hook (no thumb), e.g. carrying a bar.</summary>
        Hook = 5,
    }

    /// <summary>
    /// One interactable object in a grasp scenario. Declares the physical size
    /// (simulated scenario geometry, not measured reality) and the set of
    /// grasp shapes that can hold it. Size semantics are deterministic:
    /// factories encode the aperture thresholds so "different sizes" produce
    /// different allowed-shape sets.
    /// </summary>
    public sealed class GraspObjectFixture
    {
        /// <summary>Aperture a pad pinch can span (metres).</summary>
        public const float MaxPinchAperture = 0.06f;
        /// <summary>Minimum diameter a whole-hand power wrap can close around (metres).</summary>
        public const float MinPowerDiameter = 0.03f;
        /// <summary>Minimum bar diameter a finger hook can carry (metres).</summary>
        public const float MinHookDiameter = 0.015f;

        public int ObjectId;
        public float SizeMetres;
        public bool IsSphere;
        /// <summary>When true a two-finger thumb+index grasp on this fixture is a lateral pinch.</summary>
        public bool LateralWhenPinch;
        public IReadOnlyList<GraspShape> AllowedShapes;

        public static GraspObjectFixture Cylinder(int objectId, float sizeMetres, bool lateralWhenPinch = false)
        {
            var shapes = new List<GraspShape>();
            if (sizeMetres <= MaxPinchAperture) { shapes.Add(GraspShape.Pinch); shapes.Add(GraspShape.LateralPinch); }
            if (sizeMetres <= MaxPinchAperture * 2f) shapes.Add(GraspShape.Tripod);
            if (sizeMetres >= MinPowerDiameter) shapes.Add(GraspShape.PowerCylinder);
            if (sizeMetres >= MinHookDiameter) shapes.Add(GraspShape.Hook);
            return new GraspObjectFixture
            {
                ObjectId = objectId, SizeMetres = sizeMetres,
                IsSphere = false, LateralWhenPinch = lateralWhenPinch, AllowedShapes = shapes,
            };
        }

        public static GraspObjectFixture Sphere(int objectId, float sizeMetres)
        {
            var shapes = new List<GraspShape>();
            if (sizeMetres <= MaxPinchAperture) { shapes.Add(GraspShape.Pinch); shapes.Add(GraspShape.LateralPinch); }
            if (sizeMetres <= MaxPinchAperture * 2f) shapes.Add(GraspShape.Tripod);
            if (sizeMetres >= MinPowerDiameter) shapes.Add(GraspShape.PowerSphere);
            if (sizeMetres >= MinHookDiameter) shapes.Add(GraspShape.Hook);
            return new GraspObjectFixture
            {
                ObjectId = objectId, SizeMetres = sizeMetres,
                IsSphere = true, AllowedShapes = shapes,
            };
        }

        /// <summary>A thin flat object (card) whose two-finger grasp is lateral by construction.</summary>
        public static GraspObjectFixture FlatCard(int objectId, float sizeMetres)
        {
            return new GraspObjectFixture
            {
                ObjectId = objectId, SizeMetres = sizeMetres,
                IsSphere = false, LateralWhenPinch = true,
                AllowedShapes = new[] { GraspShape.LateralPinch, GraspShape.Pinch, GraspShape.Hook },
            };
        }

        /// <summary>A bar meant to be carried by a fingers-only hook.</summary>
        public static GraspObjectFixture HookBar(int objectId, float sizeMetres)
        {
            return new GraspObjectFixture
            {
                ObjectId = objectId, SizeMetres = sizeMetres,
                IsSphere = false, AllowedShapes = new[] { GraspShape.Hook },
            };
        }

        public bool Allows(GraspShape shape)
        {
            var shapes = AllowedShapes;
            if (shapes == null) return false;
            for (int i = 0; i < shapes.Count; i++)
                if (shapes[i] == shape) return true;
            return false;
        }
    }

    /// <summary>One success/failure line of the grasp scenario log.</summary>
    public struct GraspAttemptLog
    {
        public double Time;
        public FingerContactHand Hand;
        public int ObjectId;
        public GraspShape Shape;
        /// <summary>True when the grasp/release succeeded; false for a logged failure.</summary>
        public bool Success;
        /// <summary>Deterministic machine-readable reason (e.g. "acquired", "shape_not_allowed", "no_policy_satisfied").</summary>
        public string Reason;
        /// <summary>Sequence of the transition/event that produced this entry.</summary>
        public ulong TriggerSequence;
    }

    /// <summary>
    /// H09-101: finger-driven grasp scenario runtime. Consumes the accepted
    /// H08 contact events through the accepted
    /// <see cref="BimanualGraspCoordinator"/> (never re-developing contact
    /// confirmation or grasp acquisition) and adds the scenario layer:
    /// recognition of lateral-pinch and fingers-only hook grasps, object-size
    /// compatibility, and a success/failure log per grasp and release attempt.
    ///
    /// Shared grasp owners stay read-only: this file is task-owned, it does
    /// not modify the coordinator, the state machine or any rig/router code,
    /// and it emits no contact events of its own (no ghost terminals).
    /// </summary>
    public sealed class GLMH09101Runtime
    {
        private readonly Dictionary<int, GraspObjectFixture> _fixtures = new Dictionary<int, GraspObjectFixture>();
        private readonly BimanualGraspCoordinator _coordinator;
        private readonly List<GraspAttemptLog> _log = new List<GraspAttemptLog>();

        /// <summary>Live confirmed fingers per (hand, object) — mirrors contact state for failure detection only.</summary>
        private readonly Dictionary<(FingerContactHand, int), HashSet<FingerContactFinger>> _liveContacts =
            new Dictionary<(FingerContactHand, int), HashSet<FingerContactFinger>>();

        /// <summary>Hand that last acquired each object (for release attribution).</summary>
        private readonly Dictionary<int, FingerContactHand> _owner = new Dictionary<int, FingerContactHand>();

        /// <summary>Shape recognised at acquisition, kept for the matching release entry.</summary>
        private readonly Dictionary<int, GraspShape> _acquiredShape = new Dictionary<int, GraspShape>();

        /// <summary>Index of the acquisition log line per held object (composition upgrades update it in place).</summary>
        private readonly Dictionary<int, int> _acquiredLogIndex = new Dictionary<int, int>();

        public GLMH09101Runtime(IEnumerable<GraspObjectFixture> fixtures)
        {
            if (fixtures == null) throw new ArgumentNullException(nameof(fixtures));
            foreach (var f in fixtures)
            {
                if (f == null) throw new ArgumentException("null fixture");
                if (_fixtures.ContainsKey(f.ObjectId))
                    throw new ArgumentException($"duplicate fixture id {f.ObjectId}");
                _fixtures[f.ObjectId] = f;
            }

            // Hook is registered through a GraspModePolicy whose requirement is
            // "all four fingers"; the coordinator's GraspMode enum has no hook
            // member, so the policy carries GraspMode.Power and this runtime
            // re-classifies the shape from the participating finger set.
            _coordinator = new BimanualGraspCoordinator(new[]
            {
                // Most restrictive first so a fingers-only set never gets
                // swallowed by a looser policy.
                new GraspModePolicy(GraspMode.Power,
                    FingerContactFinger.Index, FingerContactFinger.Middle,
                    FingerContactFinger.Ring, FingerContactFinger.Little), // hook-shaped (no thumb)
                GraspModePolicy.Defaults()[0],  // Power: thumb + 3 of the pool
                GraspModePolicy.Defaults()[1],  // Tripod: thumb+index+middle
                GraspModePolicy.Defaults()[2],  // Pinch: thumb+index
            });
        }

        /// <summary>Scenario log: every grasp acquisition, failed attempt, release and cancel.</summary>
        public IReadOnlyList<GraspAttemptLog> Log => _log;

        /// <summary>The coordinator driving grasp authority (exposed for assertions).</summary>
        public BimanualGraspCoordinator Coordinator => _coordinator;

        /// <summary>Object id currently held by <paramref name="hand"/>, or null.</summary>
        public int? HeldObject(FingerContactHand hand)
        {
            foreach (var kv in _owner)
                if (kv.Value == hand && _acquiredShape.ContainsKey(kv.Key))
                    return kv.Key;
            return null;
        }

        /// <summary>
        /// Feeds one batch of gate-approved H08 contact events through the
        /// coordinator and records the scenario outcome. Raw Contact notices
        /// are forwarded untouched (the coordinator ignores them by design).
        /// </summary>
        public void Consume(IReadOnlyList<FingerContactEvent> events)
        {
            if (events == null) throw new ArgumentNullException(nameof(events));

            // Mirror the live contact sets for failure detection before the
            // coordinator consumes the batch (same events, read-only view).
            for (int i = 0; i < events.Count; i++) TrackLive(events[i]);

            var transitions = _coordinator.ConsumeAuthorizedFrame(events);
            // Objects held when the batch began: their terminal events are
            // releases, never failed attempts.
            var heldAtBatchStart = new HashSet<int>(_acquiredShape.Keys);
            for (int i = 0; i < transitions.Count; i++) Handle(transitions[i]);
            DetectFailedAttempts(events, heldAtBatchStart);
        }

        private void TrackLive(FingerContactEvent e)
        {
            var key = (e.Hand, e.ObjectId);
            switch (e.Type)
            {
                case FingerContactEventType.Down:
                    // A finger moving to a new object leaves the old one.
                    var emptied = new List<(FingerContactHand, int)>();
                    foreach (var kv in _liveContacts)
                        if (kv.Key.Item1 == e.Hand && kv.Key.Item2 != e.ObjectId && kv.Value.Remove(e.Finger)
                            && kv.Value.Count == 0)
                            emptied.Add(kv.Key);
                    for (int i = 0; i < emptied.Count; i++) _liveContacts.Remove(emptied[i]);
                    if (!_liveContacts.TryGetValue(key, out var set))
                        _liveContacts[key] = set = new HashSet<FingerContactFinger>();
                    set.Add(e.Finger);
                    break;
                case FingerContactEventType.Up:
                case FingerContactEventType.Cancel:
                    if (_liveContacts.TryGetValue(key, out var s)) s.Remove(e.Finger);
                    break;
            }
        }

        private void Handle(in GraspTransition t)
        {
            switch (t.Type)
            {
                case GraspTransitionType.GraspAcquired: OnAcquired(t); break;
                case GraspTransitionType.GraspMaintained:
                    if (t.Reason == GraspTransitionReason.GraspCompositionChanged)
                        OnCompositionChanged(t);
                    break;
                case GraspTransitionType.GraspReleased: OnReleased(t, "released"); break;
                case GraspTransitionType.GraspCancelled: OnReleased(t, "cancelled"); break;
            }
            // Plain Maintained ticks and handover bookkeeping need no log lines.
        }

        private void OnAcquired(in GraspTransition t)
        {
            var fixture = _fixtures.TryGetValue(t.ObjectId, out var f) ? f : null;
            var shape = Classify(t, fixture);
            _owner[t.ObjectId] = t.OwnerHand;
            _acquiredShape[t.ObjectId] = shape;

            if (fixture == null)
            {
                _log.Add(Entry(t, shape, false, "unknown_object"));
                _acquiredLogIndex[t.ObjectId] = _log.Count - 1;
                return;
            }
            _log.Add(Entry(t, shape, fixture.Allows(shape), fixture.Allows(shape) ? "acquired" : "shape_not_allowed"));
            _acquiredLogIndex[t.ObjectId] = _log.Count - 1;
        }

        private void OnCompositionChanged(in GraspTransition t)
        {
            if (!_acquiredShape.ContainsKey(t.ObjectId)) return;
            var fixture = _fixtures.TryGetValue(t.ObjectId, out var f) ? f : null;
            var shape = Classify(t, fixture);
            _acquiredShape[t.ObjectId] = shape;
            // Upgrade the acquisition log entry in place: the episode is one
            // grasp attempt whose shape stabilised as fingers joined.
            if (_acquiredLogIndex.TryGetValue(t.ObjectId, out var idx) && idx < _log.Count)
            {
                var line = _log[idx];
                line.Shape = shape;
                if (fixture != null)
                {
                    line.Success = fixture.Allows(shape);
                    line.Reason = line.Success ? "acquired" : "shape_not_allowed";
                }
                _log[idx] = line;
            }
        }

        private void OnReleased(in GraspTransition t, string reason)
        {
            var shape = _acquiredShape.TryGetValue(t.ObjectId, out var s) ? s : Classify(t, null);
            _acquiredShape.Remove(t.ObjectId);
            _acquiredLogIndex.Remove(t.ObjectId);
            _owner.Remove(t.ObjectId);
            _log.Add(Entry(t, shape, true, reason));
        }

        private void DetectFailedAttempts(IReadOnlyList<FingerContactEvent> events, HashSet<int> heldAtBatchStart)
        {
            foreach (var e in events)
            {
                if (e.Type != FingerContactEventType.Up && e.Type != FingerContactEventType.Cancel) continue;
                var key = (e.Hand, e.ObjectId);
                if (!_liveContacts.TryGetValue(key, out var set)) continue;
                if (set.Count != 0) continue;
                _liveContacts.Remove(key);
                if (heldAtBatchStart.Contains(e.ObjectId) || _acquiredShape.ContainsKey(e.ObjectId))
                    continue; // a real grasp ended; its release/cancel is already logged
                _log.Add(new GraspAttemptLog
                {
                    Time = e.Time, Hand = e.Hand, ObjectId = e.ObjectId,
                    Shape = default, Success = false,
                    Reason = "no_policy_satisfied", TriggerSequence = e.Sequence,
                });
            }
        }

        private GraspShape Classify(in GraspTransition t, GraspObjectFixture fixture)
        {
            bool thumb = false;
            int count = 0;
            var fingers = t.ParticipatingFingers;
            if (fingers != null)
                foreach (var finger in fingers)
                {
                    count++;
                    if (finger == FingerContactFinger.Thumb) thumb = true;
                }

            if (count == 0)
                return fixture != null && fixture.IsSphere ? GraspShape.PowerSphere : GraspShape.PowerCylinder;
            if (!thumb) return GraspShape.Hook;
            if (count >= 4) return fixture != null && fixture.IsSphere ? GraspShape.PowerSphere : GraspShape.PowerCylinder;
            if (count == 3) return GraspShape.Tripod;
            // Two fingers, thumb + index: fixture geometry decides pad vs lateral.
            return fixture != null && fixture.LateralWhenPinch ? GraspShape.LateralPinch : GraspShape.Pinch;
        }

        private GraspAttemptLog Entry(in GraspTransition t, GraspShape shape, bool success, string reason) =>
            new GraspAttemptLog
            {
                Time = t.Time, Hand = t.HasOwner ? t.OwnerHand : t.ReceiverHand ?? t.OwnerHand,
                ObjectId = t.ObjectId, Shape = shape, Success = success,
                Reason = reason, TriggerSequence = t.TriggeringEventSequence,
            };
    }
}
