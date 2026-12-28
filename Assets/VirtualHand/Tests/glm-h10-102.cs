// Archived rotation observer for offline regression only. Never drives scene ownership.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Interaction.Grasp;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>How the object is currently oriented relative to the grasp.</summary>
    public enum ObjectOrientation
    {
        /// <summary>Initial grasp orientation.</summary>
        Upright = 0,
        /// <summary>Rotated around the grasp axis (still upright-ish).</summary>
        Rotated = 1,
        /// <summary>Flipped beyond 90° from the initial orientation.</summary>
        Flipped = 2,
        /// <summary>Returned to within the flip tolerance of upright.</summary>
        Restored = 3,
    }

    /// <summary>One logged rotate/flip event.</summary>
    public struct RotationLogEntry
    {
        public double Time;
        public int ObjectId;
        /// <summary>Cumulative rotation around the grasp axis (radians, signed).</summary>
        public float CumulativeRotationRad;
        /// <summary>Cumulative flip angle from the initial orientation (radians, 0..π).</summary>
        public float FlipAngleRad;
        public ObjectOrientation Orientation;
        /// <summary>"rotate", "flip_start", "flip_complete", "flip_restored", "refused_not_held".</summary>
        public string Reason;
    }

    /// <summary>
    /// H10-102: single-hand sphere/cylinder rotate-and-flip scenario layer.
    ///
    /// Deterministic software-only simulation: while an object is held
    /// (caller-declared, e.g. from an accepted grasp layer), caller-supplied
    /// twist and flip observations accumulate into rotation/flip state.
    /// Rotation is signed and unbounded (a cylinder can be spun); flip is the
    /// tilt away from the initial orientation, bounded to 0..π, and the
    /// object is Flipped once past 90° and Restored when it comes back.
    /// Sphere fixtures rotate without a preferred axis; cylinder fixtures
    /// rotate about their long axis only (twists about other axes are flips).
    ///
    /// Emits scenario logs only — never contact events — and touches no
    /// shared contact/grasp/routing owner.
    /// </summary>
    public sealed class GLMH10102Runtime
    {
        /// <summary>Flip angle (rad) beyond which the object counts as flipped.</summary>
        public const float FlipThresholdRad = Mathf.PI / 2f;

        /// <summary>
        /// r3 review: authoritative transition source — a delegate over the
        /// Host's DrainGraspTransitions(). When bound, BeginRotate ONLY
        /// accepts transitions the Host actually published (drained here);
        /// caller-fabricated structs can never mark held.
        /// </summary>
        private Func<GraspTransition[]> _authoritativeTransitions;

        /// <summary>
        /// r3 review: binds the authoritative coordinator stream. After
        /// binding, BeginRotate validates against Host-published
        /// transitions only; the synthetic explicit-transition path is
        /// disabled. One-time binding at setup.
        /// </summary>
        public void BindAuthoritySource(Func<GraspTransition[]> drainGraspTransitions)
        {
            _authoritativeTransitions = drainGraspTransitions ??
                throw new ArgumentNullException(nameof(drainGraspTransitions));
        }

        private sealed class State
        {
            public bool IsSphere;
            public Quaternion LastPalmRelativeRotation;
            public float CumulativeRotation;
            public float FlipAngle;
            public ObjectOrientation Orientation = ObjectOrientation.Upright;
            public bool FlipLogged;
            // Rework r4: cumulative rotation derived from CANONICAL
            // palm-relative Quaternion samples (geodesic composition).
            public Quaternion CumulativeRotationQuaternion = Quaternion.identity;
            // Rework r4: the ACTUAL contact phases the object went through.
            public List<ContactPhase> ContactPhases = new List<ContactPhase>();
            // Rework r5: absolute-sample lineage. RotateFromSample derives
            // the signed delta from consecutive CANONICAL samples; the
            // lineage (previous sample time + source epoch) gates admission
            // so a stale or duplicate sample cannot double-count.
            public bool HasLastSample;
            public double LastSampleTime;
            public string LastSampleSource;
            // r8 review (v3 spec): false until a legal first sample (or an
            // explicit BeginRotate seed) establishes the baseline rotation.
            public bool HasBaseline;
            // r6: monotone |delta| accumulation — the traveled arc story
            // (the signed CumulativeRotation can cancel on back-twist).
            public float TraveledArc;
            // True once at least one absolute sample has been processed —
            // after that the caller-supplied scalar path is refused (the
            // object's rotation story comes from samples only).
            public bool SampleDriven;
            // r7 review: cumulative |swing| displacement — rotation about
            // axes ⊥ the twist axis never enters the twist ledger.
            public float SwingDisplacement;
            // r7 review: orthogonal-axis control observations — every
            // accepted sample whose swing component exceeded the twist
            // component (the object was driven about a non-twist axis).
            public int OrthogonalAxisEvents;
        }

        /// <summary>Rework r4: one recorded contact phase of the object.</summary>
        public struct ContactPhase
        {
            public string Phase;
            public double EnteredTimeSeconds;
            public double ExitedTimeSeconds;
        }

        /// <summary>
        /// Rework r4: machine-readable observability verdict for the rotation
        /// angle. A sphere's rotation about its axis changes NOTHING
        /// observable; calling code must branch on this instead of receiving
        /// a silent 0.
        /// </summary>
        public enum AngleObservability
        {
            Observable = 0,
            Unobservable = 1,
            NotHeld = 2,
        }

        private readonly Dictionary<int, State> _held = new Dictionary<int, State>();
        // r3 review: object ids armed by an authoritative GraspAcquired that
        // has not been spent on a BeginRotate yet.
        private readonly HashSet<int> _consumedAuthorityIds = new HashSet<int>();
        private readonly List<RotationLogEntry> _log = new List<RotationLogEntry>();

        /// <summary>Scenario log (rotate/flip transitions).</summary>
        public IReadOnlyList<RotationLogEntry> Log => _log;

        /// <summary>Whether the object is currently simulated as held for rotation.</summary>
        public bool IsHeld(int objectId) => _held.ContainsKey(objectId);

        /// <summary>Cumulative signed rotation around the grasp axis (radians).</summary>
        public float CumulativeRotation(int objectId) =>
            _held.TryGetValue(objectId, out var s) ? s.CumulativeRotation : 0f;

        /// <summary>Current flip angle away from the initial orientation (radians, 0..π).</summary>
        public float FlipAngle(int objectId) =>
            _held.TryGetValue(objectId, out var s) ? s.FlipAngle : 0f;

        /// <summary>The last actual palm-relative orientation ledgered for the object (rework r2).</summary>
        public Quaternion LastPalmRelativeRotationOf(int objectId) =>
            _held.TryGetValue(objectId, out var s) ? s.LastPalmRelativeRotation : Quaternion.identity;

        /// <summary>
        /// Marks the object as held for rotation ONLY through a confirmed
        /// owner transition (rework r2): the caller passes the authoritative
        /// GraspAcquired from the accepted coordinator stream. Raw caller
        /// claims without a transition are refused.
        /// <paramref name="isSphere"/> selects the sphere (axis-free)
        /// versus cylinder (long-axis) model.
        /// </summary>
        public bool BeginRotate(int objectId, bool isSphere, double time, GraspTransition acquireTransition,
            Quaternion? initialPalmRelativeRotation = null)
        {
            if (acquireTransition.Type != GraspTransitionType.GraspAcquired ||
                acquireTransition.ObjectId != objectId ||
                !acquireTransition.HasOwner)
                return false;
            if (_held.ContainsKey(objectId)) return false;

            // r3 review: when an authoritative stream is bound, the
            // transition must be one the Host ACTUALLY published — a
            // fabricated struct cannot mark held.
            if (_authoritativeTransitions != null &&
                !_consumedAuthorityIds.Contains(objectId))
                return false;

            var state = new State
            {
                IsSphere = isSphere,
                // r8 review (v3 spec): with an EXPLICIT seed the acquire is
                // the initial absolute sample (the caller's actual pose) —
                // the first RotateFromSample derives its delta from it.
                // WITHOUT a seed the baseline is UNSET: the first LEGAL
                // sample becomes the baseline (net and arc stay 0 for that
                // frame), and an invalid first sample refuses without
                // poisoning anything. The old implicit identity seed made
                // a non-neutral held object accrue phantom first-sample
                // travel from its own initial pose.
                HasBaseline = initialPalmRelativeRotation.HasValue,
                HasLastSample = initialPalmRelativeRotation.HasValue,
                LastSampleTime = time,
                LastSampleSource = string.Empty,
                LastPalmRelativeRotation = Canonicalize(
                    initialPalmRelativeRotation ?? Quaternion.identity),
            };
            state.ContactPhases.Add(new ContactPhase { Phase = "on_fingertip", EnteredTimeSeconds = time });
            _held[objectId] = state;
            _consumedAuthorityIds.Remove(objectId); // one-shot: the armed transition is spent
            _log.Add(Entry(objectId, 0f, 0f, ObjectOrientation.Upright, "rotate_ready", time));
            return true;
        }

        /// <summary>
        /// r3 review: consume one pass of the authoritative stream. Every
        /// GraspAcquired transition the Host published for
        /// <paramref name="objectId"/> arms that object for one BeginRotate;
        /// transitions for other objects are drained too (the Host queue is
        /// consume-once). Returns the number of transitions consumed.
        /// </summary>
        public int PumpAuthority()
        {
            if (_authoritativeTransitions == null)
                throw new InvalidOperationException(
                    "no authority source bound - call BindAuthoritySource first");
            int armed = 0;
            foreach (var t in _authoritativeTransitions())
            {
                if (t.Type == GraspTransitionType.GraspAcquired && t.HasOwner)
                {
                    _consumedAuthorityIds.Add(t.ObjectId);
                    armed++;
                }
            }
            return armed;
        }

        /// <summary>Ends the rotation scenario for the object (idempotent).</summary>
        public void EndRotate(int objectId, double time)
        {
            if (_held.Remove(objectId))
                _log.Add(Entry(objectId, 0f, 0f, ObjectOrientation.Upright, "rotate_ended", time));
        }

        /// <summary>
        /// Applies one twist observation derived from an ACTUAL orientation
        /// sample: the signed angle between the previous and current
        /// palm-relative object rotation (rework r2), plus the palm-relative
        /// quaternion itself for the ledger. Refused when not held.
        /// </summary>
        public bool Rotate(int objectId, float deltaRadians, Quaternion palmRelativeRotation, double time)
        {
            if (float.IsNaN(deltaRadians) || float.IsInfinity(deltaRadians))
                throw new ArgumentException("rotation must be finite");
            if (!_held.TryGetValue(objectId, out var s)) return false;
            // Rework r5: once absolute samples drive the object's rotation
            // story, the caller-supplied scalar path is refused — mixing a
            // synthesized delta with sample-derived deltas would corrupt the
            // cumulative ledger.
            if (s.SampleDriven) return false;

            s.LastPalmRelativeRotation = palmRelativeRotation;
            s.CumulativeRotation += deltaRadians;
            // Rework r4: accumulate the CANONICAL palm-relative Quaternion
            // sample itself (composed from the ledgered samples), so the
            // completion output carries an actual orientation, not only a
            // scalar sum.
            s.CumulativeRotationQuaternion = palmRelativeRotation * s.CumulativeRotationQuaternion;
            EnsurePhase(s, "twisting", time);
            _log.Add(Entry(objectId, s.CumulativeRotation, s.FlipAngle, s.Orientation, "rotate", time));
            return true;
        }

        /// <summary>
        /// Rework r5 (the frozen review demand): process one ABSOLUTE
        /// palm-relative orientation sample. The signed twist delta is
        /// DERIVED from the previous sample (shortest signed geodesic angle
        /// on the shared twist axis, q and -q equivalent), never taken from
        /// the caller. Admission requires strictly newer sample time and an
        /// unchanged source epoch — a stale, duplicate or cross-source
        /// sample is refused without touching the cumulative ledger.
        /// </summary>
        public bool RotateFromSample(int objectId, Quaternion palmRelativeRotation,
            double time, string sourceEpoch)
        {
            if (!float.IsFinite(palmRelativeRotation.x) || !float.IsFinite(palmRelativeRotation.y) ||
                !float.IsFinite(palmRelativeRotation.z) || !float.IsFinite(palmRelativeRotation.w))
                throw new ArgumentException("palm-relative rotation must be finite");
            if (double.IsNaN(time) || double.IsInfinity(time))
                throw new ArgumentException("sample time must be finite");
            // r6 (hb-20261202-1517): a zero-norm quaternion is not a rotation
            // — Quaternion.Inverse of it is undefined and it would poison the
            // delta ledger exactly like the r5 identity-seed bug. Non-empty
            // lineage is mandatory from the first sample: the BEGIN seed
            // (empty source) only arms the gate, it does not bypass it.
            if (palmRelativeRotation.x * palmRelativeRotation.x + palmRelativeRotation.y * palmRelativeRotation.y + palmRelativeRotation.z * palmRelativeRotation.z + palmRelativeRotation.w * palmRelativeRotation.w < 1e-10f)
                throw new ArgumentException(
                    "palm-relative rotation must be a non-zero quaternion");
            if (string.IsNullOrEmpty(sourceEpoch))
                throw new ArgumentException("source epoch is mandatory and non-empty");
            if (!_held.TryGetValue(objectId, out var s)) return false;

            // r8 review (v3 spec): a default-seeded object has NO baseline
            // yet. The first LEGAL sample becomes the baseline with net and
            // arc 0 for that frame; it never produces travel. The causal
            // gate still applies (r6): the baseline must be strictly newer
            // than the acquire. If this frame is INVALID (thrown above) or
            // causally impossible, the baseline stays unset — nothing is
            // poisoned.
            if (!s.HasBaseline)
            {
                if (time <= s.LastSampleTime) return false;
                s.HasBaseline = true;
                s.HasLastSample = true;
                s.SampleDriven = true;
                s.LastSampleTime = time;
                s.LastSampleSource = sourceEpoch;
                s.LastPalmRelativeRotation = Canonicalize(palmRelativeRotation);
                EnsurePhase(s, "twisting", time);
                _log.Add(Entry(objectId, 0f, s.FlipAngle, s.Orientation, "rotate_baseline", time));
                return true;
            }

            if (s.HasLastSample)
            {
                // r6 lineage gate: applies from the FIRST sample (the seed's
                // empty epoch arms it, not bypasses it). The first sample
                // must still be strictly newer than the acquire time; every
                // later sample must be strictly newer and same-epoch.
                if (time <= s.LastSampleTime) return false;
                if (!string.IsNullOrEmpty(s.LastSampleSource) &&
                    !string.Equals(s.LastSampleSource, sourceEpoch, StringComparison.Ordinal))
                    return false;

                // Signed twist delta between consecutive ABSOLUTE samples:
                // delta = q_cur * inverse(q_prev). r7 review: the delta is
                // DECOMPOSED into swing (axis ⊥ palm Y) + twist (axis ∥
                // palm Y) — swing about X must contribute ZERO twist, not
                // its full magnitude with a borrowed sign. q and -q of the
                // same rotation yield the same decomposition (both
                // quaternion signs are canonicalized).
                Quaternion prev = Canonicalize(s.LastPalmRelativeRotation);
                Quaternion cur = Canonicalize(palmRelativeRotation);
                // r8: q * inverse(q) is identity only up to float rounding;
                // coincident samples must book EXACTLY zero travel, so the
                // delta is identity when the canonical quats are collinear.
                float collinear = prev.x * cur.x + prev.y * cur.y +
                    prev.z * cur.z + prev.w * cur.w;
                Quaternion delta = Mathf.Abs(collinear) >= 1f - 1e-6f
                    ? Quaternion.identity
                    : Canonicalize(cur * Quaternion.Inverse(prev));
                float magnitude = 2f * Mathf.Acos(Mathf.Clamp(
                    Mathf.Abs(delta.w), -1f, 1f));

                // r7 review: swing/twist decomposition of the delta about
                // the palm-relative long axis (Y) for the cylinder model.
                // The sphere is axis-free — every displacement is twist.
                float angle = 0f;
                if (s.IsSphere)
                {
                    angle = magnitude;
                }
                else
                {
                    Quaternion twist = SwingTwist(delta, Vector3.up, out var swing);
                    float twistMagnitude = 2f * Mathf.Acos(Mathf.Clamp(
                        Mathf.Abs(twist.w), -1f, 1f));
                    // Sign: the twist quaternion's axis is ±palm-Y by
                    // construction; its dot with +Y disambiguates direction.
                    angle = twist.y >= 0f ? twistMagnitude : -twistMagnitude;
                    // r7: the swing component about an axis ⊥ Y is NOT
                    // twist — it flows to the flip/orthogonal-axis story,
                    // never into the cumulative twist ledger.
                    float swingMagnitude = 2f * Mathf.Acos(Mathf.Clamp(
                        Mathf.Abs(swing.w), -1f, 1f));
                    s.SwingDisplacement += swingMagnitude;
                    if (swingMagnitude > twistMagnitude)
                        s.OrthogonalAxisEvents++;
                }

                // r6: the ledger keeps BOTH stories — the signed net angle
                // (twist displacement, can cancel) and the traveled arc
                // (monotone |delta| accumulation, can only grow).
                s.CumulativeRotation += angle;
                s.TraveledArc += magnitude;
                s.CumulativeRotationQuaternion = delta * s.CumulativeRotationQuaternion;
            }

            s.HasLastSample = true;
            s.SampleDriven = true;
            s.LastSampleTime = time;
            s.LastSampleSource = sourceEpoch;
            s.LastPalmRelativeRotation = palmRelativeRotation;
            EnsurePhase(s, "twisting", time);
            _log.Add(Entry(objectId, s.CumulativeRotation, s.FlipAngle, s.Orientation, "rotate", time));
            return true;
        }

        /// <summary>q and -q are the same rotation: fix one sign for delta math.</summary>
        private static Quaternion Canonicalize(Quaternion q)
        {
            return q.w < 0f
                ? new Quaternion(-q.x, -q.y, -q.z, -q.w)
                : q;
        }

        /// <summary>
        /// r7 review: decomposes a rotation q (in the palm-relative frame)
        /// into twist about <paramref name="twistAxis"/> and the residual
        /// swing. Returns the twist quaternion; outputs the swing via
        /// <paramref name="swing"/>. Standard swing-twist factorization:
        /// projection of the rotation axis onto the twist axis, then
        /// renormalization (degenerate: axis ⊥ twist axis → identity twist,
        /// all swing).
        /// </summary>
        private static Quaternion SwingTwist(Quaternion q, Vector3 twistAxis, out Quaternion swing)
        {
            Vector3 axis = new Vector3(q.x, q.y, q.z);
            Vector3 projection = Vector3.Project(axis, twistAxis);
            if (projection.sqrMagnitude < 1e-12f)
            {
                swing = q;
                return Quaternion.identity;
            }
            Quaternion twist = new Quaternion(
                projection.x, projection.y, projection.z, q.w);
            float norm = Mathf.Sqrt(
                twist.x * twist.x + twist.y * twist.y +
                twist.z * twist.z + twist.w * twist.w);
            if (norm < 1e-8f)
            {
                swing = q;
                return Quaternion.identity;
            }
            twist = new Quaternion(twist.x / norm, twist.y / norm,
                twist.z / norm, twist.w / norm);
            swing = Canonicalize(Quaternion.Inverse(twist) * q);
            return Canonicalize(twist);
        }

        /// <summary>
        /// Rework r4: the cumulative rotation as a CANONICAL palm-relative
        /// Quaternion (composed from the ledgered samples); identity when
        /// no sample has been applied.
        /// </summary>
        public Quaternion CumulativeRotationQuaternionOf(int objectId)
        {
            State s;
            return _held.TryGetValue(objectId, out s)
                ? s.CumulativeRotationQuaternion
                : Quaternion.identity;
        }

        /// <summary>
        /// r6: the TRAVELED ARC — the monotone accumulation of |delta| over
        /// every accepted sample. Back-twisting cancels the signed net
        /// CumulativeRotation but never this; distinguish the two stories.
        /// </summary>
        public float TraveledArcOf(int objectId)
        {
            State s;
            return _held.TryGetValue(objectId, out s) ? s.TraveledArc : 0f;
        }

        /// <summary>
        /// r7 review: cumulative |swing| displacement (rotation about axes
        /// ⊥ the palm-relative long axis) — the orthogonal-axis story the
        /// twist ledger must NOT absorb.
        /// </summary>
        public float SwingDisplacementOf(int objectId)
        {
            State s;
            return _held.TryGetValue(objectId, out s) ? s.SwingDisplacement : 0f;
        }

        /// <summary>
        /// r7 review: how many accepted samples were dominated by swing
        /// (swing magnitude > twist magnitude) — the orthogonal-axis
        /// control comparator for the frozen acceptance matrix.
        /// </summary>
        public int OrthogonalAxisEventsOf(int objectId)
        {
            State s;
            return _held.TryGetValue(objectId, out s) ? s.OrthogonalAxisEvents : 0;
        }

        /// <summary>Rework r4: the ACTUAL contact phases recorded for the object.</summary>
        public IReadOnlyList<ContactPhase> ContactPhasesOf(int objectId)
        {
            State s;
            return _held.TryGetValue(objectId, out s)
                ? (IReadOnlyList<ContactPhase>)s.ContactPhases
                : (IReadOnlyList<ContactPhase>)Array.Empty<ContactPhase>();
        }

        /// <summary>
        /// Rework r4: records an explicit contact phase transition (e.g.
        /// "on_fingertip" at acquire, "twisting" at first Rotate, "in_palm"
        /// on completion). Re-asserting the current phase is idempotent;
        /// each phase keeps its enter/exit timestamps.
        /// </summary>
        public void RecordContactPhase(int objectId, string phase, double time)
        {
            if (!_held.TryGetValue(objectId, out var s)) return;
            EnsurePhase(s, phase, time);
        }

        private static void EnsurePhase(State s, string phase, double time)
        {
            if (s.ContactPhases.Count > 0 &&
                s.ContactPhases[s.ContactPhases.Count - 1].Phase == phase)
                return; // already the open phase
            if (s.ContactPhases.Count > 0)
            {
                var last = s.ContactPhases[s.ContactPhases.Count - 1];
                if (last.ExitedTimeSeconds == 0d)
                {
                    s.ContactPhases[s.ContactPhases.Count - 1] = new ContactPhase
                    {
                        Phase = last.Phase,
                        EnteredTimeSeconds = last.EnteredTimeSeconds,
                        ExitedTimeSeconds = time,
                    };
                }
            }
            s.ContactPhases.Add(new ContactPhase { Phase = phase, EnteredTimeSeconds = time });
        }

        /// <summary>
        /// Angular error (radians) between the current palm-relative rotation
        /// and a completion target: |target - cumulative| for a cylinder's
        /// long-axis twist. For a sphere the orientation about the axis is
        /// UNOBSERVABLE by design (labelled), so callers pass
        /// completionTarget = cumulative and the error is defined as 0.
        /// </summary>
        public float AngularError(int objectId, float completionTargetRad)
        {
            if (!_held.TryGetValue(objectId, out var s)) return float.NaN;
            if (s.IsSphere) return 0f; // unobservable rotation about the axis (labelled)
            return Mathf.Abs(completionTargetRad - s.CumulativeRotation);
        }

        /// <summary>
        /// Rework r4: MACHINE-READABLE typed verdict for the angle against a
        /// completion target. A sphere yields AngleObservability.Unobservable
        /// (rotation about the axis changes nothing observable); a non-held
        /// object yields NotHeld; otherwise Observable with the computed error.
        /// </summary>
        public AngleObservability TryComputeAngularError(int objectId, float completionTargetRad, out float errorRad)
        {
            errorRad = float.NaN;
            State s;
            if (!_held.TryGetValue(objectId, out s)) return AngleObservability.NotHeld;
            if (s.IsSphere) return AngleObservability.Unobservable;
            errorRad = Mathf.Abs(completionTargetRad - s.CumulativeRotation);
            return AngleObservability.Observable;
        }

        /// <summary>
        /// Applies one tilt observation: radians away from the initial
        /// orientation (0..π). Crossing 90° logs a flip; coming back logs a
        /// restore. Refused when the object is not held.
        /// </summary>
        public bool Tilt(int objectId, float angleRadFromInitial, double time)
        {
            if (float.IsNaN(angleRadFromInitial) || float.IsInfinity(angleRadFromInitial))
                throw new ArgumentException("tilt must be finite");
            if (angleRadFromInitial < 0f) angleRadFromInitial = 0f;
            if (angleRadFromInitial > Mathf.PI) angleRadFromInitial = Mathf.PI;
            if (!_held.TryGetValue(objectId, out var s)) return false;

            s.FlipAngle = angleRadFromInitial;
            var previous = s.Orientation;
            if (angleRadFromInitial >= FlipThresholdRad)
            {
                s.Orientation = ObjectOrientation.Flipped;
                if (!s.FlipLogged)
                {
                    s.FlipLogged = true;
                    _log.Add(Entry(objectId, s.CumulativeRotation, s.FlipAngle, s.Orientation, "flip_complete", time));
                    return true;
                }
            }
            else if (s.FlipLogged && previous == ObjectOrientation.Flipped)
            {
                s.Orientation = ObjectOrientation.Restored;
                s.FlipLogged = false;
                _log.Add(Entry(objectId, s.CumulativeRotation, s.FlipAngle, s.Orientation, "flip_restored", time));
                return true;
            }
            else
            {
                s.Orientation = ObjectOrientation.Rotated;
            }
            return true;
        }

        private static RotationLogEntry Entry(int objectId, float rotation, float flip,
            ObjectOrientation orientation, string reason, double time) =>
            new RotationLogEntry
            {
                Time = time, ObjectId = objectId,
                CumulativeRotationRad = rotation, FlipAngleRad = flip,
                Orientation = orientation, Reason = reason,
            };
    }
}
