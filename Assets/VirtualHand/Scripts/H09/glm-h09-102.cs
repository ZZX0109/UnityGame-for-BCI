using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Grasp
{
    /// <summary>Why a held object left the grasp in the simulation.</summary>
    public enum GraspLossKind
    {
        None = 0,
        /// <summary>Hold force fell below the weight demand (slip-out).</summary>
        SlipOut = 1,
        /// <summary>Tangential slip exceeded the fixture's tolerance.</summary>
        SlipExceeded = 2,
        /// <summary>Contact ended through Cancel (tracking loss) — drop.</summary>
        Cancelled = 3,
        /// <summary>Contact ended through Up — deliberate release, not a loss.</summary>
        Released = 4,
    }

    /// <summary>
    /// Synthetic grasp-physics configuration for one fixture. Everything here
    /// is a labelled simulation parameter (Unity scenario), never a claim
    /// about real friction, mass or forces.
    /// </summary>
    public struct GraspPhysicsConfig
    {
        /// <summary>Coulomb-style simulated friction coefficient of the fixture surface.</summary>
        public float FrictionCoefficient;
        /// <summary>Simulated object mass (kg) used for the hold-force demand.</summary>
        public float MassKg;
        /// <summary>Simulated gravity (m/s²); positive down.</summary>
        public float GravityMetresPerS2;
        /// <summary>Maximum tolerated tangential slip before SlipExceeded (metres).</summary>
        public float MaxSlipMetres;
        /// <summary>Simulated grasp aperture of the fixture (metres; 0 for none).</summary>
        public float SizeMetres;

        public static GraspPhysicsConfig Default(int objectId, float massKg, float friction, float sizeMetres) =>
            new GraspPhysicsConfig
            {
                FrictionCoefficient = friction,
                MassKg = massKg,
                GravityMetresPerS2 = 9.81f,
                MaxSlipMetres = 0.01f,
                SizeMetres = sizeMetres,
            };
    }

    /// <summary>One diagnostic observation of the simulated grasp state.</summary>
    public struct GraspDiagnostics
    {
        public int ObjectId;
        /// <summary>Simulated hold force the fingers must supply (N = kg·m/s²).</summary>
        public float HoldForceDemandN;
        /// <summary>Simulated available friction-grip force from the current squeeze (N).</summary>
        public float GripForceAvailableN;
        /// <summary>Accumulated tangential slip this episode (metres).</summary>
        public float SlipMetres;
        /// <summary>Simulated angular momentum proxy carried by the held object.</summary>
        public float InertiaProxyKgM2PerS;
        /// <summary>Current loss state (None while held).</summary>
        public GraspLossKind Loss;
    }

    /// <summary>
    /// H09-102: simulation of grasp constraint, friction, inertia, slip and
    /// drop as a deterministic software layer over accepted H09 contracts.
    ///
    /// Design (synthetic-only, per spec):
    ///  - The squeeze force comes from the recorded finger aperture collapse
    ///    rate; grip available = squeeze × friction coefficient.
    ///  - Hold demand = mass × gravity (+ acceleration demand from the
    ///    object's simulated inertial motion).
    ///  - Tangential slip accumulates whenever demand exceeds available grip
    ///    (object-local, episode-scoped); exceeding the tolerance ends the
    ///    episode as SlipOut/SlipExceeded.
    ///  - Cancel terminals always end in a drop; Up terminals are releases.
    ///
    /// Nothing here writes Rigidbody state, owns contacts, emits events or
    /// claims real forces: the numbers are evidence-labelled simulation
    /// observations for rehabilitation-scenario feedback.
    /// </summary>
    public sealed class GLMH09102Runtime
    {
        private readonly Dictionary<int, GraspPhysicsConfig> _configs = new Dictionary<int, GraspPhysicsConfig>();

        private sealed class Episode
        {
            public int ObjectId;
            public FingerContactHand Hand;
            public double StartTime;
            public float SqueezeN;
            public float SlipMetres;
            public float SlipVelocity;
            public Vector3 Velocity;
            public Vector3 LastObjectPosition;
            public bool HasLastPosition;
            public GraspDiagnostics Diagnostics;
            /// <summary>Rework r4: sequence of the owner transition that opened this episode; stale terminals are gated against it.</summary>
            public ulong AcquireSequence;
        }

        private readonly Dictionary<int, Episode> _held = new Dictionary<int, Episode>();
        private readonly List<string> _log = new List<string>();
        private readonly bool _allowSyntheticStarts;
        /// <summary>
        /// Rework r5: per-object watermark of the highest CONSUMED owner
        /// transition sequence. It survives episode close, so a re-delivered
        /// acquire for an already-consumed episode can never reopen it.
        /// </summary>
        private readonly Dictionary<int, ulong> _lastConsumedSequence = new Dictionary<int, ulong>();

        /// <summary>Squeeze force (N) applied when all grasping fingers are fully closed.</summary>
        public float MaxSqueezeForceN = 30f;

        /// <summary>Default production runtime: episodes open ONLY through the authorized owner transition stream.</summary>
        public GLMH09102Runtime() : this(allowRawSyntheticStarts: false)
        {
        }

        /// <summary>
        /// Rework r3: raw starts are forbidden by default. Passing
        /// <paramref name="allowRawSyntheticStarts"/> = true creates an
        /// explicitly ISOLATED synthetic runtime (labelled in every log
        /// line) for unit fixtures — it can never be toggled on an
        /// existing production instance.
        /// </summary>
        public GLMH09102Runtime(bool allowRawSyntheticStarts)
        {
            _allowSyntheticStarts = allowRawSyntheticStarts;
        }

        /// <summary>Registers (or replaces) the physics config for one fixture id.</summary>
        public void Register(int objectId, GraspPhysicsConfig config)
        {
            // Rework r2: reject EVERY non-finite value, then range-check.
            if (!IsFinite(config.MassKg) || config.MassKg <= 0f)
                throw new ArgumentException("mass must be finite and positive");
            if (!IsFinite(config.FrictionCoefficient) || config.FrictionCoefficient < 0f)
                throw new ArgumentException("friction must be finite and non-negative");
            if (!IsFinite(config.GravityMetresPerS2) || config.GravityMetresPerS2 <= 0f)
                throw new ArgumentException("gravity must be finite and positive");
            if (!IsFinite(config.MaxSlipMetres) || config.MaxSlipMetres <= 0f)
                throw new ArgumentException("max slip must be finite and positive");
            if (!IsFinite(config.SizeMetres) || config.SizeMetres < 0f)
                throw new ArgumentException("size must be finite and non-negative");
            _configs[objectId] = config;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        /// <summary>Simulation log lines (acquire/slip/drop/release diagnostics).</summary>
        public IReadOnlyList<string> Log => _log;

        /// <summary>Diagnostics for a held object, or default when not held.</summary>
        public GraspDiagnostics Diagnostics(int objectId) =>
            _held.TryGetValue(objectId, out var ep) ? ep.Diagnostics : default;

        /// <summary>True when the object is currently simulated as held.</summary>
        public bool IsHeld(int objectId) => _held.ContainsKey(objectId);

        /// <summary>
        /// Begins a simulated hold (r3: PRIVATE — only the authorized owner
        /// transition stream may open episodes in production).
        /// <paramref name="aperture01"/> is the current finger aperture
        /// (0..1 squeeze ratio) reported by the control layer.
        /// </summary>
        private bool BeginHold(int objectId, FingerContactHand hand, double time, float aperture01, ulong acquireSequence)
        {
            if (_held.ContainsKey(objectId))
            {
                _log.Add($"{time:F3} object {objectId}: acquire refused (episode already open — requires a confirmed terminal first)");
                return false;
            }
            if (!_configs.TryGetValue(objectId, out var cfg))
            {
                _log.Add($"{time:F3} object {objectId}: acquire refused (no physics config)");
                return false;
            }
            var ep = new Episode
            {
                ObjectId = objectId,
                Hand = hand,
                StartTime = time,
                SqueezeN = Mathf.Clamp01(aperture01) * MaxSqueezeForceN,
                AcquireSequence = acquireSequence,
            };
            ep.Diagnostics = new GraspDiagnostics { ObjectId = objectId };
            UpdateForces(ep, cfg, velocity: Vector3.zero, dt: 0f);
            _held[objectId] = ep;
            _log.Add($"{time:F3} object {objectId}: acquired squeeze={ep.SqueezeN:F2}N grip={ep.Diagnostics.GripForceAvailableN:F2}N demand={ep.Diagnostics.HoldForceDemandN:F2}N");
            return true;
        }

        /// <summary>
        /// Rework r3: explicit ISOLATED synthetic raw start, available only
        /// on runtimes constructed with allowRawSyntheticStarts: true.
        /// Every synthetic line is labelled so owner-path and synthetic
        /// episodes can never be conflated (ownership separation preserved).
        /// </summary>
        public bool BeginSyntheticHold(int objectId, FingerContactHand hand, double time, float aperture01)
        {
            if (!_allowSyntheticStarts)
                throw new InvalidOperationException(
                    "raw synthetic starts are forbidden on this runtime; episodes may only open via ConsumeOwnerTransitions (construct with allowRawSyntheticStarts: true for an isolated fixture runtime)");
            bool opened = BeginHold(objectId, hand, time, aperture01, acquireSequence: 0);
            if (opened) _log.Add($"{time:F3} object {objectId}: [SYNTHETIC] raw start accepted in isolated fixture runtime");
            return opened;
        }

        /// <summary>
        /// Advances the simulation one deterministic step: object motion
        /// (velocity in m/s) feeds the inertial demand; friction, slip and
        /// loss are re-evaluated. Returns the current loss kind (None while
        /// held); the episode ends automatically on SlipOut/SlipExceeded.
        /// </summary>
        public GraspLossKind Step(int objectId, Vector3 velocity, float dt, double time)
        {
            if (!_held.TryGetValue(objectId, out var ep)) return GraspLossKind.None;
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
                throw new ArgumentException("dt must be finite and positive");
            var cfg = _configs[objectId];

            ep.SlipMetres += SlipIncrement(ep, cfg, velocity, dt);
            UpdateForces(ep, cfg, velocity, dt);
            ep.Diagnostics.SlipMetres = ep.SlipMetres;

            if (ep.Diagnostics.HoldForceDemandN > ep.Diagnostics.GripForceAvailableN &&
                ep.SlipMetres >= cfg.MaxSlipMetres)
            {
                EndLost(ep, GraspLossKind.SlipOut, time,
                    $"slip {ep.SlipMetres * 1000f:F1}mm exceeded tolerance with grip {ep.Diagnostics.GripForceAvailableN:F2}N < demand {ep.Diagnostics.HoldForceDemandN:F2}N");
                return GraspLossKind.SlipOut;
            }
            if (ep.SlipMetres >= cfg.MaxSlipMetres)
            {
                EndLost(ep, GraspLossKind.SlipExceeded, time,
                    $"tangential slip {ep.SlipMetres * 1000f:F1}mm exceeded {cfg.MaxSlipMetres * 1000f:F1}mm");
                return GraspLossKind.SlipExceeded;
            }
            return GraspLossKind.None;
        }

        /// <summary>
        /// Ends the episode through the contact layer: Cancel is a drop,
        /// Up is a deliberate release. Returns the terminal loss kind.
        /// </summary>
        public GraspLossKind EndHold(int objectId, FingerContactEventType terminal, double time)
        {
            if (!_held.TryGetValue(objectId, out var ep)) return GraspLossKind.None;
            switch (terminal)
            {
                case FingerContactEventType.Cancel:
                    EndLost(ep, GraspLossKind.Cancelled, time, "tracking cancelled mid-grasp (drop)");
                    return GraspLossKind.Cancelled;
                case FingerContactEventType.Up:
                    _held.Remove(objectId);
                    ep.Diagnostics.Loss = GraspLossKind.Released;
                    _log.Add($"{time:F3} object {objectId}: released slip={ep.SlipMetres * 1000f:F1}mm");
                    return GraspLossKind.Released;
                default:
                    throw new ArgumentException("terminal must be Up or Cancel");
            }
        }

        private void EndLost(Episode ep, GraspLossKind kind, double time, string detail)
        {
            ep.Diagnostics.Loss = kind;
            _held.Remove(ep.ObjectId);
            _log.Add($"{time:F3} object {ep.ObjectId}: {kind} — {detail}");
        }

        private static float SlipIncrement(Episode ep, GraspPhysicsConfig cfg, Vector3 velocity, float dt)
        {
            // Euler-integrated slip: unbalanced (demand − grip) force becomes a
            // slip acceleration; the slip velocity integrates into episode-
            // scoped object-local displacement.
            float demand = Demand(ep, cfg, velocity);
            float available = ep.SqueezeN * cfg.FrictionCoefficient;
            float excess = Mathf.Max(0f, demand - available);
            ep.SlipVelocity += (excess / cfg.MassKg) * dt;
            return ep.SlipVelocity * dt;
        }

        private static float Demand(Episode ep, GraspPhysicsConfig cfg, Vector3 velocity)
        {
            // Gravity demand + inertial demand from simulated acceleration.
            float gravity = cfg.MassKg * cfg.GravityMetresPerS2;
            float inertia = cfg.MassKg * velocity.magnitude / Mathf.Max(0.016f, 1f); // per-step proxy
            return gravity + inertia;
        }

        private void UpdateForces(Episode ep, GraspPhysicsConfig cfg, Vector3 velocity, float dt)
        {
            ep.Diagnostics.HoldForceDemandN = Demand(ep, cfg, velocity);
            ep.Diagnostics.GripForceAvailableN = ep.SqueezeN * cfg.FrictionCoefficient;
            ep.Diagnostics.InertiaProxyKgM2PerS = cfg.MassKg * velocity.magnitude;
            ep.Diagnostics.SlipMetres = ep.SlipMetres;
        }

        /// <summary>
        /// Rework r2: opens/closes simulator episodes ONLY from the accepted
        /// owner transition stream (BimanualGraspCoordinator). GraspAcquired
        /// opens a hold (with the reported aperture); GraspReleased /
        /// GraspCancelled close it (Cancel = drop). No episode is ever
        /// opened or overwritten without a confirmed owner transition.
        /// Rework r4: terminals are gated by EPISODE IDENTITY — the episode
        /// remembers the acquire TransitionSequence and a terminal whose
        /// sequence is not strictly newer is a stale re-delivery (e.g. a
        /// replayed release from a previous episode of the same object)
        /// and is refused without touching the episode. Host authority is
        /// consumed read-only; nothing here mutates the stream.
        /// Rework r5: DOWNSTREAM-CONSUMED transition idempotency — a
        /// per-object watermark of consumed TransitionSequences survives
        /// episode close, so a re-delivered acquire(1) after its release(2)
        /// is refused (no episode reopen) and out-of-order (older)
        /// transitions never consume. Only strictly-newer sequences for the
        /// object are consumed and advance the watermark; a fresh episode's
        /// open (if any) still requires the hold to be closed first.
        /// Rework r6: the watermark records the OBSERVED TERMINAL ORDERING
        /// independently of whether the terminal can close a hold — a
        /// terminal delivered BEFORE its acquire (registered-but-unheld
        /// object) is an ordering fact that must block a late-first
        /// acquire from opening a ghost episode. Zero sequences are not
        /// trusted owner transitions and are refused for every event kind.
        /// </summary>
        public int ConsumeOwnerTransitions(IReadOnlyList<GraspTransition> transitions, float aperture01)
        {
            if (transitions == null) throw new ArgumentNullException(nameof(transitions));
            int changed = 0;
            foreach (var t in transitions)
            {
                switch (t.Type)
                {
                    case GraspTransitionType.GraspAcquired:
                        if (!t.HasOwner) break;
                        if (t.TransitionSequence == 0ul)
                        {
                            _log.Add($"{t.Time:F3} object {t.ObjectId}: acquire refused (untrusted zero sequence — a trusted owner transition carries a positive TransitionSequence)");
                            break;
                        }
                        if (_lastConsumedSequence.TryGetValue(t.ObjectId, out var consumed) &&
                            t.TransitionSequence <= consumed)
                        {
                            _log.Add($"{t.Time:F3} object {t.ObjectId}: acquire refused (duplicate/out-of-order transition sequence {t.TransitionSequence} <= last consumed {consumed} — episode already terminated)");
                            break;
                        }
                        if (BeginHold(t.ObjectId, t.OwnerHand, t.Time, aperture01, t.TransitionSequence))
                        {
                            _lastConsumedSequence[t.ObjectId] = t.TransitionSequence;
                            changed++;
                        }
                        break;

                    case GraspTransitionType.GraspReleased:
                        if (t.TransitionSequence == 0ul)
                        {
                            _log.Add($"{t.Time:F3} object {t.ObjectId}: terminal refused (untrusted zero sequence — a trusted owner transition carries a positive TransitionSequence)");
                            break;
                        }
                        if (_held.TryGetValue(t.ObjectId, out var heldEp) &&
                            heldEp.AcquireSequence < t.TransitionSequence)
                        {
                            EndHold(t.ObjectId, FingerContactEventType.Up, t.Time);
                            _lastConsumedSequence[t.ObjectId] = t.TransitionSequence;
                            changed++;
                        }
                        else if (_held.ContainsKey(t.ObjectId))
                        {
                            _log.Add($"{t.Time:F3} object {t.ObjectId}: terminal refused (stale sequence {t.TransitionSequence} <= acquire sequence of the open episode — re-delivery from a previous episode)");
                        }
                        else
                        {
                            RecordObservedOrdering(t.ObjectId, t.TransitionSequence, t.Time);
                        }
                        break;

                    case GraspTransitionType.GraspCancelled:
                        if (t.TransitionSequence == 0ul)
                        {
                            _log.Add($"{t.Time:F3} object {t.ObjectId}: terminal refused (untrusted zero sequence — a trusted owner transition carries a positive TransitionSequence)");
                            break;
                        }
                        if (_held.TryGetValue(t.ObjectId, out var cancelEp) &&
                            cancelEp.AcquireSequence < t.TransitionSequence)
                        {
                            EndHold(t.ObjectId, FingerContactEventType.Cancel, t.Time);
                            _lastConsumedSequence[t.ObjectId] = t.TransitionSequence;
                            changed++;
                        }
                        else if (_held.ContainsKey(t.ObjectId))
                        {
                            _log.Add($"{t.Time:F3} object {t.ObjectId}: terminal refused (stale sequence {t.TransitionSequence} <= acquire sequence of the open episode — re-delivery from a previous episode)");
                        }
                        else
                        {
                            RecordObservedOrdering(t.ObjectId, t.TransitionSequence, t.Time);
                        }
                        break;
                }
            }
            return changed;
        }

        /// <summary>
        /// Rework r6: an observed terminal ordering is a fact about the host
        /// stream even when no hold can close (registered-but-unheld
        /// object). Recording it — per object, strictly-newer only — keeps
        /// a later re-delivered acquire from opening a ghost episode for an
        /// ordering that was already superseded. The host stream itself is
        /// still consumed read-only.
        /// </summary>
        private void RecordObservedOrdering(int objectId, ulong sequence, double time)
        {
            ulong current;
            if (!_lastConsumedSequence.TryGetValue(objectId, out current) || sequence > current)
            {
                _lastConsumedSequence[objectId] = sequence;
                _log.Add($"{time:F3} object {objectId}: terminal ordering recorded (sequence {sequence} observed with no open episode — ordering fact, no hold closed)");
            }
            else
            {
                _log.Add($"{time:F3} object {objectId}: terminal observed (sequence {sequence} already consumed — no episode change)");
            }
        }
    }
}
