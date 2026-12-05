// GLM-H08-111 (P0): non-grasp motion — push, slide and constrained pull
// WITHOUT establishing grasp ownership, over the accepted H08-110 contact
// feed (FingerContactEvent stream) and the accepted H08-112 region
// contract. The processor computes STRICTLY BOUNDED force commands from
// (confirmed contact, surface normal, user displacement); the caller's
// physics seam (Rigidbody.AddForceAtPosition or an equivalent test double)
// applies them. Ownership is never claimed: IsOwner is false by
// construction and every command carries the SIMULATED truth marker.
//
// Bounding contract (spec: 每步值有界；下一物理步停止):
//   - normal push force ∈ [0, MaxForceN] along the contact normal
//     (degenerate/reversed normals are refused),
//   - slide force ∈ [0, MaxForceN] in the tangent plane (normal component
//     stripped) toward the user displacement direction,
//   - constrained pull moves ONLY along the declared axis (slot/drawer):
//     the axis-parallel component of the displacement drives the force,
//     everything else is refused as OffAxis,
//   - when the confirming contact disappears (Up/Cancel/loss), the next
//     Step() emits a zero command — motion stops within ONE physics step.
// No Transform writes, no Rigidbody ownership, no fabricated success.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Interaction.NonGrasp
{
    /// <summary>Which bounded non-grasp motion a command asks for.</summary>
    public enum NonGraspMotionKind
    {
        None = 0,
        Push = 1,
        Slide = 2,
        ConstrainedPull = 3,
    }

    /// <summary>Why a motion request was refused this step.</summary>
    public enum NonGraspMotionRefusal
    {
        None = 0,
        NoContact = 1,          // no confirming contact this episode
        DegenerateNormal = 2,   // normal length ~ 0
        ReversedNormal = 3,     // displacement against the contact normal
        OffAxis = 4,            // pull displacement left the declared axis
        NonFiniteInput = 5,     // NaN/Inf displacement or axis
        RigidbodyMissing = 6,   // dynamic body required but absent
        KinematicBody = 7,      // kinematic/static bodies refuse forces
        NoPullAxis = 8,         // constrained pull without an axis
    }

    /// <summary>
    /// One bounded force command. Applied only through the caller's
    /// physics seam; values are newtons, SIMULATED provenance.
    /// </summary>
    public struct NonGraspMotionCommand
    {
        public NonGraspMotionKind Kind;
        public NonGraspMotionRefusal Refusal;
        /// <summary>Bounded force in newtons (world frame).</summary>
        public Vector3 Force;
        /// <summary>Contact point the force acts at (world).</summary>
        public Vector3 Position;
        /// <summary>True when this command stops the episode (zero force).</summary>
        public bool Terminates;
    }

    /// <summary>
    /// Frozen per-target motion profile (SI units, all bounds strictly
    /// enforced before any command leaves the processor).
    /// </summary>
    public sealed class NonGraspMotionTargetProfile
    {
        public int ObjectId;
        /// <summary>Maximum push/slide force magnitude, newtons.</summary>
        public float MaxForceN = 10f;
        /// <summary>Maximum constrained-pull force magnitude, newtons.</summary>
        public float MaxPullForceN = 15f;
        /// <summary>
        /// Declared axis for constrained pull in the object's LOCAL frame
        /// (unit vector on validation). Null = the object is not a
        /// slot/drawer and pull is refused.
        /// </summary>
        public Vector3? LocalPullAxis;
        /// <summary>
        /// Pull axis tolerance: the displacement's off-axis component may
        /// not exceed this fraction of its axis-parallel component.
        /// </summary>
        public float PullAxisTolerance = 0.5f;

        public NonGraspMotionTargetProfile(int objectId)
        {
            ObjectId = objectId;
        }
    }

    /// <summary>
    /// Computes bounded non-grasp motion commands from the contact feed.
    /// One processor instance owns ONE object id and ONE contact episode.
    /// r5 (review): the contact point and normal are stored PER CONFIRMED
    /// MEMBER (hand, finger) — a global single point applied the force at
    /// a finger that had already lifted whenever a second finger confirmed
    /// after the first and then departed.
    /// </summary>
    public sealed class NonGraspMotionProcessor
    {
        /// <summary>One confirmed member's latest known contact geometry.</summary>
        struct MemberContact
        {
            public Vector3 Point;
            public Vector3 Normal;
            public ulong Sequence;
        }

        readonly NonGraspMotionTargetProfile _profile;
        readonly Dictionary<FingerContactHand, HashSet<FingerContactFinger>> _contacts =
            new Dictionary<FingerContactHand, HashSet<FingerContactFinger>>();
        readonly Dictionary<FingerContactHand,
            Dictionary<FingerContactFinger, MemberContact>> _memberContacts =
            new Dictionary<FingerContactHand,
                Dictionary<FingerContactFinger, MemberContact>>();

        Vector3 _lastDisplacement;
        bool _hasDisplacement;
        bool _hasContact;
        ulong _lastSequence;
        bool _hasSequence;

        public NonGraspMotionProcessor(NonGraspMotionTargetProfile profile)
        {
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            if (profile.ObjectId < 0)
                throw new ArgumentException("object id must be non-negative",
                    nameof(profile));
            if (profile.MaxForceN <= 0f || profile.MaxPullForceN <= 0f)
                throw new ArgumentException("force bounds must be positive",
                    nameof(profile));
            _contacts[FingerContactHand.Left] = new HashSet<FingerContactFinger>();
            _contacts[FingerContactHand.Right] = new HashSet<FingerContactFinger>();
            _memberContacts[FingerContactHand.Left] =
                new Dictionary<FingerContactFinger, MemberContact>();
            _memberContacts[FingerContactHand.Right] =
                new Dictionary<FingerContactFinger, MemberContact>();
        }

        public int ObjectId => _profile.ObjectId;
        public bool IsOwner => false; // non-grasp motion NEVER claims ownership
        public bool HasActiveContact => _hasContact;
        public NonGraspMotionTargetProfile Profile => _profile;

        /// <summary>
        /// Drains one feed batch for this object (sequence watermark,
        /// atomic rejection as in the accepted H08-110 processor).
        /// </summary>
        public IReadOnlyList<FingerContactEvent> ConsumeAuthorizedEvents(
            IReadOnlyList<FingerContactEvent> feed)
        {
            if (feed == null) throw new ArgumentNullException(nameof(feed));
            ulong watermark = _hasSequence ? _lastSequence : 0UL;
            bool hasWatermark = _hasSequence;
            foreach (var e in feed)
            {
                if (e.ObjectId != _profile.ObjectId) continue;
                if (hasWatermark && e.Sequence <= watermark)
                    throw new InvalidOperationException(
                        $"contact feed sequence regressed: {e.Sequence} <= {watermark}");
                watermark = e.Sequence;
                hasWatermark = true;
            }
            var consumed = new List<FingerContactEvent>();
            foreach (var e in feed)
            {
                if (e.ObjectId != _profile.ObjectId) continue;
                _lastSequence = e.Sequence;
                _hasSequence = true;
                UpdateContact(e);
                consumed.Add(e);
            }
            return consumed;
        }

        void UpdateContact(FingerContactEvent e)
        {
            switch (e.Type)
            {
                case FingerContactEventType.Down:
                    // the ONLY confirmed-contact entry (r2: Contact is raw
                    // pre-debounce detection and must never qualify)
                    _contacts[e.Hand].Add(e.Finger);
                    _hasContact = true;
                    StoreMember(e);
                    break;
                case FingerContactEventType.Held:
                    // r3 (review): Held refreshes the geometry ONLY when the
                    // emitting finger itself holds a CONFIRMED membership -
                    // a Held from a finger that never confirmed Down (or
                    // already lifted) must not steer this object's forces.
                    if (_contacts[e.Hand].Contains(e.Finger))
                        StoreMember(e);
                    break;
                case FingerContactEventType.Contact:
                    // r2 (review): raw detection BEFORE debounce — it must
                    // NOT establish contact or re-arm an ended episode.
                    // r3 (review): the same per-finger confirmed-membership
                    // gate applies - an unconfirmed finger on the same
                    // object must never overwrite the confirmed geometry.
                    if (_contacts[e.Hand].Contains(e.Finger))
                        StoreMember(e);
                    break;
                case FingerContactEventType.Up:
                    _contacts[e.Hand].Remove(e.Finger);
                    _memberContacts[e.Hand].Remove(e.Finger);
                    if (TotalContacts() == 0) EndEpisode();
                    break;
                case FingerContactEventType.Cancel:
                    _contacts[e.Hand].Remove(e.Finger);
                    _memberContacts[e.Hand].Remove(e.Finger);
                    if (TotalContacts() == 0) EndEpisode();
                    break;
            }
        }

        /// <summary>r5: the member's own latest point/normal (sequence-stamped).</summary>
        void StoreMember(FingerContactEvent e)
        {
            _memberContacts[e.Hand][e.Finger] = new MemberContact
            {
                Point = e.Point,
                Normal = Normalized(e.Normal),
                Sequence = e.Sequence,
            };
        }

        /// <summary>
        /// r5: the active contact geometry for the next command — picked
        /// from the CONFIRMED members only, latest sequence first (the
        /// freshest confirmed touch steers; a lifted finger's stale point
        /// is never used because its member entry is removed on Up/Cancel).
        /// </summary>
        bool TryGetActiveGeometry(out Vector3 point, out Vector3 normal)
        {
            point = Vector3.zero;
            normal = Vector3.zero;
            ulong bestSequence = 0;
            bool any = false;
            foreach (var handPair in _memberContacts)
            {
                foreach (var member in handPair.Value)
                {
                    if (!_contacts[handPair.Key].Contains(member.Key))
                        continue;
                    if (!any || member.Value.Sequence > bestSequence)
                    {
                        bestSequence = member.Value.Sequence;
                        point = member.Value.Point;
                        normal = member.Value.Normal;
                        any = true;
                    }
                }
            }
            return any;
        }

        static Vector3 Normalized(Vector3 n) =>
            n.sqrMagnitude > 1e-6f ? n.normalized : Vector3.zero;

        int TotalContacts() =>
            _contacts[FingerContactHand.Left].Count +
            _contacts[FingerContactHand.Right].Count;

        void EndEpisode()
        {
            _hasContact = false;
            _memberContacts[FingerContactHand.Left].Clear();
            _memberContacts[FingerContactHand.Right].Clear();
            _hasDisplacement = false;
        }

        /// <summary>
        /// Explicit episode cancellation (tracking loss, source change,
        /// object reset). The NEXT Step() emits a terminating zero command.
        /// </summary>
        public void CancelOnLoss()
        {
            _contacts[FingerContactHand.Left].Clear();
            _contacts[FingerContactHand.Right].Clear();
            EndEpisode();
        }

        /// <summary>
        /// Records the user displacement for this physics step (world
        /// metres; typically the hand anchor's delta since the last step).
        /// Non-finite input is refused immediately.
        /// </summary>
        public void SetUserDisplacement(Vector3 worldDelta)
        {
            if (!IsFinite(worldDelta))
                throw new ArgumentException(
                    "user displacement must be finite", nameof(worldDelta));
            _lastDisplacement = worldDelta;
            _hasDisplacement = true;
        }

        /// <summary>
        /// Computes THIS physics step's bounded command for the requested
        /// motion kind against the object transform (for local-axis pulls).
        /// The recorded displacement is CONSUMED: one user delta drives at
        /// most one bounded command — a later tick without fresh input
        /// emits nothing (r2: no force without new user motion).
        /// Returns a terminating zero command when the episode is over.
        /// </summary>
        public NonGraspMotionCommand Step(NonGraspMotionKind kind, Transform objectTransform)
        {
            var cmd = new NonGraspMotionCommand { Kind = NonGraspMotionKind.None };

            if (!_hasContact || !_hasDisplacement)
            {
                // episode over (or never started): stop within one step
                cmd.Refusal = NoContactRefusal();
                cmd.Force = Vector3.zero;
                cmd.Terminates = !_hasContact;
                return cmd;
            }

            Vector3 displacement = _lastDisplacement;
            _hasDisplacement = false; // r2: consume — no repeated free force
            _lastDisplacement = Vector3.zero;
            if (displacement.sqrMagnitude < 1e-12f)
            {
                cmd.Refusal = NonGraspMotionRefusal.None;
                return cmd; // no user motion this step: nothing to apply
            }

            switch (kind)
            {
                case NonGraspMotionKind.Push:
                    return StepPush(displacement, cmd);
                case NonGraspMotionKind.Slide:
                    return StepSlide(displacement, cmd);
                case NonGraspMotionKind.ConstrainedPull:
                    return StepPull(displacement, objectTransform, cmd);
                default:
                    cmd.Refusal = NonGraspMotionRefusal.None;
                    return cmd;
            }
        }

        NonGraspMotionRefusal NoContactRefusal() =>
            _hasContact ? NonGraspMotionRefusal.None : NonGraspMotionRefusal.NoContact;

        NonGraspMotionCommand StepPush(Vector3 displacement, NonGraspMotionCommand cmd)
        {
            cmd.Kind = NonGraspMotionKind.Push;
            if (!TryGetActiveGeometry(out Vector3 point, out Vector3 normalRaw) ||
                normalRaw.sqrMagnitude < 1e-6f)
            {
                cmd.Refusal = NonGraspMotionRefusal.DegenerateNormal;
                return cmd;
            }
            Vector3 normal = normalRaw.normalized;
            float drive = Vector3.Dot(displacement, normal);
            if (drive <= 0f)
            {
                cmd.Refusal = NonGraspMotionRefusal.ReversedNormal;
                return cmd;
            }
            // BOUNDED: force scales with the normal drive up to the cap.
            float magnitude = Mathf.Min(
                drive * NormalGainPerMeter, _profile.MaxForceN);
            cmd.Force = normal * magnitude;
            // r5 (review): apply at the latest CONFIRMED member's contact
            // point — never at a lifted finger's stale position
            cmd.Position = point;
            return cmd;
        }

        NonGraspMotionCommand StepSlide(Vector3 displacement, NonGraspMotionCommand cmd)
        {
            cmd.Kind = NonGraspMotionKind.Slide;
            if (!TryGetActiveGeometry(out Vector3 point, out Vector3 normalRaw) ||
                normalRaw.sqrMagnitude < 1e-6f)
            {
                cmd.Refusal = NonGraspMotionRefusal.DegenerateNormal;
                return cmd;
            }
            Vector3 normal = normalRaw.normalized;
            // tangent-plane projection: the normal component is STRIPPED,
            // never allowed to sneak a push through the slide path
            Vector3 tangent = displacement - Vector3.Dot(displacement, normal) * normal;
            float magnitude = Mathf.Min(
                tangent.magnitude * TangentGainPerMeter, _profile.MaxForceN);
            cmd.Force = tangent.normalized * magnitude;
            // r5: apply at the latest CONFIRMED member's contact point
            cmd.Position = point;
            return cmd;
        }

        NonGraspMotionCommand StepPull(Vector3 displacement,
            Transform objectTransform, NonGraspMotionCommand cmd)
        {
            cmd.Kind = NonGraspMotionKind.ConstrainedPull;
            if (!_profile.LocalPullAxis.HasValue)
            {
                cmd.Refusal = NonGraspMotionRefusal.NoPullAxis;
                return cmd;
            }
            if (objectTransform == null)
            {
                cmd.Refusal = NonGraspMotionRefusal.RigidbodyMissing;
                return cmd;
            }
            Vector3 axis = objectTransform.TransformDirection(
                _profile.LocalPullAxis.Value).normalized;
            float along = Vector3.Dot(displacement, axis);
            Vector3 offAxis = displacement - along * axis;
            if (offAxis.magnitude > _profile.PullAxisTolerance * Mathf.Abs(along)
                && offAxis.magnitude > 1e-4f)
            {
                cmd.Refusal = NonGraspMotionRefusal.OffAxis;
                cmd.Force = Vector3.zero;
                return cmd;
            }
            float magnitude = Mathf.Min(
                Mathf.Abs(along) * PullGainPerMeter, _profile.MaxPullForceN);
            // pull follows the SIGNED axis: pushing back returns the drawer
            cmd.Force = axis * (Mathf.Sign(along) * magnitude);
            // r5: apply at the latest CONFIRMED member's contact point
            TryGetActiveGeometry(out cmd.Position, out _);
            return cmd;        }

        /// <summary>
        /// Gating helper: dynamic rigidbodies accept forces, kinematic or
        /// missing ones do not (the caller checks BEFORE applying).
        /// </summary>
        public static bool CanApplyTo(Rigidbody body)
        {
            if (body == null) return false;
            return !body.isKinematic;
        }

        // gains are deliberately constants: the FORCE CAPS are the
        // contract, gains only shape the ramp toward them.
        const float NormalGainPerMeter = 400f;
        const float TangentGainPerMeter = 400f;
        const float PullGainPerMeter = 400f;

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y)
            && !float.IsInfinity(v.z);
    }
}
