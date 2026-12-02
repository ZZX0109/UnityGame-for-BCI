using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>
    /// GLM-H08-021: adapter that connects validated canonical fingertip
    /// frames to the generic contact state machine — no keyboard-specific
    /// behaviour. Per (hand, finger) it pairs the fingertip's canonical pose
    /// with a caller-supplied collider observation (object id + contact
    /// point + signed distance), feeding the state machine through its
    /// public Step() API and collecting events via DrainEvents().
    /// Validity gating: a fingertip the buffer marked invalid or without a
    /// pose produces a Valid=false sample — the state machine cancels that
    /// episode, so loss and recovery never create ghost Downs. Segment
    /// resets (source switch) cancel BOTH hands' live episodes exactly once.
    /// Pose truth and contact truth stay separate: the adapter only projects
    /// geometry, it never grades a contact.
    /// </summary>
    public sealed class FrameContactAdapter
    {
        /// <summary>One collider observation for one fingertip (caller-declared frame).</summary>
        public struct CollisionObservation
        {
            /// <summary>Caller-defined object id (non-keyboard).</summary>
            public int ObjectId;
            /// <summary>Contact point IN THE COLLIDER'S FRAME (declared by the caller).</summary>
            public Vector3 Point;
            /// <summary>Contact normal in the collider's frame, expected normalized.</summary>
            public Vector3 Normal;
            /// <summary>Distance from the fingertip to the collider surface, metres (negative = inside).</summary>
            public float SignedDistance;
        }

        // canonical 26-joint array (official XR Hands ids, slot = id − 1):
        // distal fingertip slots per finger — ThumbTip=6, IndexTip=11,
        // MiddleTip=16, RingTip=21, LittleTip=26 (TrackedJoint) → 0-based
        // 5/10/15/20/25 (Thumb, Index, Middle, Ring, Little)
        static readonly int[] DistalIndices = { 5, 10, 15, 20, 25 };

        /// <summary>r3: one deterministic tick past the data stream for revocations.</summary>
        const double Epsilon = 1e-9;

        readonly FingerContactStateMachine[] _machines;
        readonly PoseReconstructionBuffer _poseSource;
        readonly Func<double> _clock;
        readonly List<FingerContactEvent> _emitted = new List<FingerContactEvent>();

        /// <summary>r4 review: optional evidence logger wired INTO the host
        /// call chain (never null = legacy behavior unchanged).</summary>
        readonly ContactEpisodeEvidenceLogger _evidence;

        /// <summary>r4: per-side identity of the last frame actually consumed (epoch+sequence).</summary>
        readonly (int Segment, ulong Sequence)?[] _lastConsumed = new (int, ulong)?[2];

        /// <summary>r4 review: reusable 26-slot buffer for joint-evidence reporting.</summary>
        readonly TrackedJointSample[] _jointEvidenceBuffer = new TrackedJointSample[26];

        /// <summary>r4 review: valid samples the wired evidence logger refused (audit counter).</summary>
        public int EvidenceGatedSamples { get; private set; }

        /// <summary>Events emitted while processing (H08 grammar, ordered).</summary>
        public IReadOnlyList<FingerContactEvent> Emitted => _emitted;

        /// <summary>Clears the collected-event list (the state machines were already drained).</summary>
        public void ClearEmitted() => _emitted.Clear();

        /// <summary>
        /// Creates the adapter. <paramref name="stateMachines"/> must contain
        /// the 2 per-hand machines (index 0 = left, 1 = right);
        /// <paramref name="poseSource"/> is the accepted H04-021 buffer the
        /// fingertip poses come from; <paramref name="clock"/> is the shared
        /// monotonic seconds source.
        /// </summary>
        public FrameContactAdapter(FingerContactStateMachine[] stateMachines,
            PoseReconstructionBuffer poseSource, Func<double> clock)
            : this(stateMachines, poseSource, clock, null)
        {
        }

        /// <summary>
        /// r4 review: overload binding an evidence logger INTO the host call
        /// chain. When <paramref name="evidence"/> is non-null the adapter
        ///  (1) records the per-finger joint evidence for EVERY frame it
        /// consumes, BEFORE any sample reaches the state machine, so a
        /// missing required joint gates eligibility even when the machine
        /// would still accept the sample; (2) refuses to step samples the
        /// logger marks ineligible (typed refusal, no machine mutation);
        /// (3) records every drained event through the logger.
        /// </summary>
        public FrameContactAdapter(FingerContactStateMachine[] stateMachines,
            PoseReconstructionBuffer poseSource, Func<double> clock,
            ContactEpisodeEvidenceLogger evidence)
        {
            if (stateMachines == null || stateMachines.Length != 2)
                throw new ArgumentException("exactly two per-hand state machines are required", nameof(stateMachines));
            _machines = stateMachines;
            _poseSource = poseSource ?? throw new ArgumentNullException(nameof(poseSource));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _evidence = evidence;
        }

        /// <summary>
        /// Process one canonical frame for one hand: for every finger with a
        /// collision observation, feed the state machine a signed-distance
        /// sample in the OBSERVER-DECLARED frame; fingertips without an
        /// observation get a far-away valid sample (tracked but not touching);
        /// fingertips without a valid pose get Valid=false (loss → Cancel,
        /// never a fabricated Up). Drains the machines' event tails into
        /// <see cref="Emitted"/>.
        /// </summary>
        public void ProcessFrame(SeatedHandSide side, PoseReconstructionBuffer.ReconstructedJoint[] snapshot,
            CollisionObservation[] observations, double timestamp)
        {
            // r14: SeatedHandSide is non-dense (Unspecified=0) — an Unspecified
            // side must be refused up front, never aliased onto the right hand.
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                throw new ArgumentException($"unsupported hand side: {side}", nameof(side));

            if (snapshot == null || observations == null || snapshot.Length != 26)
                return;

            var hand = side == SeatedHandSide.Left ? FingerContactHand.Left : FingerContactHand.Right;
            int sideIdx = hand == FingerContactHand.Left ? 0 : 1;

            // r5 review: admission is a strictly-advancing monotonic gate
            // over (epoch, sequence) per hand. r4's equality-only check
            // still admitted A/B/A (stale A after a newer B) whenever the
            // caller timestamp advanced, and sequence 0 bypassed identity
            // entirely. The gate decision happens AFTER observation
            // validation (so a malformed frame's corrected retry is not
            // dropped); the watermark commits there too.

            // r5 review: the admission watermark must commit only AFTER the
            // full-frame observation validation below — a malformed frame
            // throws BEFORE its identity is recorded, so a corrected retry
            // carrying the same (epoch, sequence) is still admissible.
            var identity = (frameSegment: snapshot[0].FrameSegment,
                            sequence: snapshot[0].FrameSequence);

            // r14 atomicity: pre-validate the FULL observation set BEFORE any
            // machine mutation — a short/malformed observations array that
            // would throw midway must leave every machine untouched. The
            // consume predicate must match the stepping loop exactly.
            for (int f = 0; f < 5; f++)
            {
                var joint = snapshot[DistalIndices[f]];
                if (!ConsumePose(joint))
                    continue;
                var obs = observations[DistalIndices[f]];
                if (!obs.Equals(default(CollisionObservation)) &&
                    (float.IsNaN(obs.SignedDistance) || float.IsInfinity(obs.SignedDistance)))
                    throw new ArgumentException($"observation for finger {f} has a non-finite SignedDistance");
            }

            // validation passed: now run the strictly-advancing gate and
            // commit the admission watermark. A frame that does not
            // ADVANCE past the last consumed (epoch, sequence) is refused
            // before any machine is stepped: same frame, stale frame, or
            // old-epoch replay. A ResetSegment legitimately advances the
            // epoch, re-arming admission.
            if (identity.sequence != 0 || _lastConsumed[sideIdx].HasValue)
            {
                if (identity.sequence == 0)
                    return; // stamped source exists but this frame carries no identity
                var last = _lastConsumed[sideIdx] ?? (int.MinValue, 0ul);
                bool advances = identity.frameSegment > last.Item1 ||
                                (identity.frameSegment == last.Item1 && identity.sequence > last.Item2);
                if (!advances)
                    return; // same frame, stale frame, or old-epoch replay
                _lastConsumed[sideIdx] = identity;
            }

            // r4 review: the consumed frame's joint evidence is audited for
            // EVERY finger channel of this hand BEFORE any sample reaches
            // the machines — a frame missing required joints can then never
            // bypass the eligibility gate. Epoch = frame segment, sequence =
            // frame sequence (the adapter's own identity lattice).
            if (_evidence != null)
            {
                for (int i = 0; i < 26; i++)
                {
                    _jointEvidenceBuffer[i] = new TrackedJointSample
                    {
                        JointId = i + 1,
                        IsValid = snapshot[i].HasPose && snapshot[i].Valid,
                    };
                }
                for (int f = 0; f < 5; f++)
                {
                    _evidence.RecordJointEvidence(hand, (FingerContactFinger)f,
                        _jointEvidenceBuffer, snapshot[0].FrameSegment,
                        snapshot[0].FrameSequence);
                }
            }

            for (int f = 0; f < 5; f++)
            {
                int idx = DistalIndices[f];
                var finger = (FingerContactFinger)f;
                var joint = snapshot[idx];

                if (!ConsumePose(joint))
                {
                    Step(hand, finger, valid: false, objectId: 0, 1f, Vector3.zero, Vector3.up, timestamp);
                    continue;
                }

                var obs = observations[idx];
                bool hasObservation = !obs.Equals(default(CollisionObservation));

                // r4 review: a VALID sample must pass the wired evidence
                // gate before it may start or continue an episode. Invalid
                // samples (revocations) above are never gated — the Cancel
                // path must stay alive.
                if (_evidence != null)
                {
                    var probe = new FingerContactSample
                    {
                        Hand = hand,
                        Finger = finger,
                        ObjectId = hasObservation ? obs.ObjectId : 0,
                        SignedDistance = hasObservation ? obs.SignedDistance : 1f,
                        Point = hasObservation ? obs.Point : joint.Pose.position,
                        Normal = hasObservation ? obs.Normal : Vector3.up,
                        Time = timestamp,
                        Valid = true,
                        TruthSource = FingerContactTruthSource.EngineCollision,
                    };
                    if (_evidence.EvaluateEligibility(in probe) != ContactEligibilityReason.Eligible)
                    {
                        EvidenceGatedSamples++;  // typed refusal, no machine mutation
                        // r4 (hb-20261202-1814): a refusal on a LIVE channel
                        // is a TERMINAL, not a hold — an open episode whose
                        // latest frame misses required joints must end now
                        // (the valid:false step emits the Cancel/Up and the
                        // evidence logger records it). A refusal on a dead
                        // channel stays a pure gate: nothing to terminate.
                        if (_machines[sideIdx].IsChannelLive(hand, finger))
                        {
                            Step(hand, finger, valid: false, objectId: 0,
                                1f, Vector3.zero, Vector3.up, timestamp);
                        }
                        continue;
                    }
                }
                if (!hasObservation)
                {
                    // tracked but not touching anything
                    Step(hand, finger, valid: true, objectId: 0, 1f,
                        joint.Pose.position, Vector3.up, timestamp);
                    continue;
                }

                Step(hand, finger, valid: true, objectId: obs.ObjectId,
                    obs.SignedDistance, obs.Point, obs.Normal, timestamp);
            }

            Drain();
        }

        /// <summary>
        /// One hand lost tracking entirely: feed Valid=false samples for all
        /// five fingers of that hand only (the other hand is untouched).
        /// r3 review: the revocation timestamp must be strictly AFTER the
        /// data stream (the FSM refuses s.Time &lt;= st.Time BEFORE testing
        /// validity, so a same-timestamp Cancel was silently swallowed,
        /// leaving a live episode alive). Revocations run at
        /// max(timestamp, newest timestamp that hand was fed + one tick).
        /// </summary>
        public void CancelLostHand(FingerContactHand hand, double timestamp)
        {
            int side = hand == FingerContactHand.Left ? 0 : 1;
            double at = timestamp;
            for (int f = 0; f < 5; f++)
            {
                if (_machines[side].TryPeekLastTime(hand, (FingerContactFinger)f, out double last) &&
                    last + Epsilon > at)
                    at = last + Epsilon;
            }

            for (int f = 0; f < 5; f++)
                Step(hand, (FingerContactFinger)f, valid: false, objectId: 0,
                    1f, Vector3.zero, Vector3.up, at);
            Drain();
        }

        /// <summary>
        /// A declared source switch: BOTH hands' live episodes are cancelled
        /// exactly once (segment semantics — loss and recovery must not
        /// create ghost Downs on the new segment).
        /// </summary>
        public void ResetSegment(double timestamp)
        {
            CancelLostHand(FingerContactHand.Left, timestamp);
            CancelLostHand(FingerContactHand.Right, timestamp);
        }

        /// <summary>
        /// r14: the joint-eligibility predicate, shared by the atomicity
        /// pre-check and the stepping loop. A fingertip held ACROSS a
        /// segment boundary (HeldPreviousSegment) is stale replay — it
        /// must cancel/no-op the episode, never produce contact (MSG-
        /// CHROME-R11: no predicted/mirror/held contact).
        ///
        /// r3 review: the gate now consumes the FULL provenance lattice —
        /// a HELD replay (even same-segment) is not fresh, an unmeasured
        /// or non-device-provenanced pose is not authorized, so none of
        /// them may drive an EngineCollision contact. Only
        /// Fresh + Measured + "device" poses qualify.
        /// </summary>
        static bool ConsumePose(PoseReconstructionBuffer.ReconstructedJoint joint)
        {
            if (!joint.HasPose || !joint.Valid)
                return false;
            if (joint.Origin != PoseReconstructionBuffer.SampleOrigin.Fresh)
                return false;              // held (either segment) is stale replay
            if (!joint.Measured)
                return false;              // predicted/reconstructed is not a measurement
            return string.Equals(joint.Provenance, "device", System.StringComparison.Ordinal);
        }

        void Step(FingerContactHand hand, FingerContactFinger finger, bool valid,
            int objectId, float signedDistance, Vector3 point, Vector3 normal, double timestamp)
        {
            int side = hand == FingerContactHand.Left ? 0 : 1;
            _machines[side].Step(new FingerContactSample
            {
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                SignedDistance = signedDistance,
                Point = point,
                Normal = normal,
                Time = timestamp,
                Valid = valid,
                TruthSource = FingerContactTruthSource.EngineCollision,
            });
        }

        void Drain()
        {
            foreach (var m in _machines)
            {
                var events = m.DrainEvents();
                _emitted.AddRange(events);
                // r4 review: drained events ARE the evidence feed — every
                // Down/Up/Cancel the machines emit reaches the logger.
                _evidence?.Record(events);
            }
        }
    }
}
