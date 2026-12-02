using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction.Manipulation;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>Phase of a fingertip-to-palm transfer scenario.</summary>
    public enum TransferPhase
    {
        /// <summary>No transfer in progress.</summary>
        None = 0,
        /// <summary>Object rests on the fingertip group of the source finger.</summary>
        OnFingertip = 1,
        /// <summary>Object slides along the finger towards the palm.</summary>
        SlidingToPalm = 2,
        /// <summary>Object rests in the palm.</summary>
        InPalm = 3,
        /// <summary>Another finger has taken the object from the palm/fingertip.</summary>
        PassedToOtherFinger = 4,
        /// <summary>The object left the hand entirely (drop).</summary>
        Dropped = 5,
    }

    /// <summary>
    /// One logged event of the fingertip/palm transfer scenario.
    /// </summary>
    public struct TransferLogEntry
    {
        public double Time;
        public FingerContactHand Hand;
        /// <summary>Finger carrying the object at the moment of this entry.</summary>
        public FingerContactFinger CarrierFinger;
        public TransferPhase Phase;
        /// <summary>Simulated travel distance along the finger (metres).</summary>
        public float TravelledMetres;
        /// <summary>Machine-readable reason (" fingertip_contact", "slid_to_palm", "pass_off", "dropped", ...).</summary>
        public string Reason;
    }

    /// <summary>
    /// H10-101: fingertip-to-palm translation and inter-finger pass-off
    /// scenario layer.
    ///
    /// Deterministic software-only simulation over a single (hand, finger)
    /// contact episode stream: the object rides the fingertip while the
    /// carrier finger stays in confirmed contact; feeding fingertip-to-palm
    /// translation distances slides it to the palm; a second finger's Down
    /// while the object is at the palm/fingertip performs a pass-off and the
    /// carrier hand-over is logged; a Cancel ends the scenario as a drop.
    ///
    /// Rework r3: rebased onto the R17 baseline - the trajectory uses
    /// the canonical PalmRelativePoseSample; no parallel sample type exists.
    /// No shared contact/grasp owner is modified: the runtime only consumes
    /// accepted H08 contact events and caller-supplied translation
    /// observations, and emits scenario logs — never contact events.
    /// </summary>
    public sealed class GLMH10101Runtime
    {
        /// <summary>Distance (m) at which the object is considered to have reached the palm.</summary>
        private readonly float _palmDistanceMetres;

        private sealed class Carry
        {
            public FingerContactFinger Carrier;
            public int ObjectId = -1;
            public TransferPhase Phase = TransferPhase.OnFingertip;
            public float Travelled;
            public Vector3 AnchorObjectLocal;
            /// <summary>Rework r3: coordinate trajectory using the R17 canonical pose sample.</summary>
            public List<PalmRelativePoseSample> Trajectory = new List<PalmRelativePoseSample>();
            /// <summary>Rework r3: positive per-carry source epoch for R17 TryCreate.</summary>
            public long SourceEpoch;
            /// <summary>
            /// Authoritative epoch of accepted runtime observations. Zero
            /// means that this carry has not consumed an accepted sample yet.
            /// </summary>
            public long AcceptedSourceEpoch;
            public long AcceptedRevision;
            public string AcceptedTargetId;
            public string AcceptedTrackingOrigin;
        }

        private readonly Dictionary<FingerContactHand, Carry> _carries =
            new Dictionary<FingerContactHand, Carry>();

        private readonly List<TransferLogEntry> _log = new List<TransferLogEntry>();
        private long _epochCounter;

        public GLMH10101Runtime(float palmDistanceMetres = 0.06f)
        {
            if (palmDistanceMetres <= 0f || float.IsNaN(palmDistanceMetres) || float.IsInfinity(palmDistanceMetres))
                throw new ArgumentException("palm distance must be finite and positive");
            _palmDistanceMetres = palmDistanceMetres;
        }

        /// <summary>Scenario log (acquire / slide / palm arrival / pass-off / drop).</summary>
        public IReadOnlyList<TransferLogEntry> Log => _log;

        /// <summary>Current phase of the given hand's transfer scenario.</summary>
        public TransferPhase PhaseOf(FingerContactHand hand) =>
            _carries.TryGetValue(hand, out var c) ? c.Phase : TransferPhase.None;

        /// <summary>Simulated travelled distance of the given hand's object (metres).</summary>
        public float Travelled(FingerContactHand hand) =>
            _carries.TryGetValue(hand, out var c) ? c.Travelled : 0f;

        /// <summary>
        /// Consumes a batch of accepted H08 contact events for scenario
        /// tracking. Duplicate terminals are ignored by design (the state
        /// machine guarantees at most one terminal per finger episode; this
        /// layer additionally de-duplicates defensively).
        /// </summary>
        public void Consume(IReadOnlyList<FingerContactEvent> events, double time)
        {
            if (events == null) throw new ArgumentNullException(nameof(events));
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                switch (e.Type)
                {
                    case FingerContactEventType.Down: OnDown(e, time); break;
                    case FingerContactEventType.Cancel: OnCancel(e, time); break;
                    case FingerContactEventType.Up: OnUp(e, time); break;
                }
            }
        }

        private void OnDown(FingerContactEvent e, double time)
        {
            if (!_carries.TryGetValue(e.Hand, out var carry))
            {
                // New carry episode on this hand, BOUND to the object id.
                _carries[e.Hand] = new Carry
                {
                    Carrier = e.Finger, ObjectId = e.ObjectId, AnchorObjectLocal = e.Point,
                    SourceEpoch = ++_epochCounter,
                    // Rework r3: NO anchor sample is fabricated here. e.Point is
                    // a caller-frame point, not a palm-relative pose - the
                    // trajectory starts at the first properly-labelled
                    // PalmRelativePoseSample from FeedTranslation.
                    Trajectory = { },
                };
                _log.Add(Entry(e.Hand, e.Finger, TransferPhase.OnFingertip, 0f, "fingertip_contact", time));
                return;
            }
            if (carry.ObjectId != e.ObjectId)
            {
                // A Down for a DIFFERENT object never disturbs the active carry.
                return;
            }

            // A second finger taking the SAME object = pass-off.
            var previous = carry.Carrier;
            carry.Carrier = e.Finger;
            carry.Phase = TransferPhase.PassedToOtherFinger;
            carry.Travelled = 0f;
            carry.AnchorObjectLocal = e.Point;
            carry.Trajectory.Clear();
            carry.AcceptedSourceEpoch = 0;
            carry.AcceptedRevision = 0;
            carry.AcceptedTargetId = null;
            carry.AcceptedTrackingOrigin = null;
            _log.Add(Entry(e.Hand, e.Finger, TransferPhase.PassedToOtherFinger, 0f,
                $"pass_off from {previous}", time));
        }

        private void OnCancel(FingerContactEvent e, double time)
        {
            // Rework r2: only a cancel on the CARRYING (hand, object) pair can
            // drop the scenario; a stale foreign-object cancel is ignored.
            if (!_carries.TryGetValue(e.Hand, out var carry) || carry.Carrier != e.Finger ||
                carry.ObjectId != e.ObjectId) return;
            _carries.Remove(e.Hand);
            _log.Add(Entry(e.Hand, e.Finger, TransferPhase.Dropped, carry.Travelled, "dropped", time));
        }

        private void OnUp(FingerContactEvent e, double time)
        {
            if (!_carries.TryGetValue(e.Hand, out var carry) || carry.Carrier != e.Finger ||
                carry.ObjectId != e.ObjectId) return;
            _carries.Remove(e.Hand);
            _log.Add(Entry(e.Hand, e.Finger, TransferPhase.Dropped, carry.Travelled, "carrier_released", time));
        }

        /// <summary>
        /// Feeds one fingertip-to-palm translation observation bound to the
        /// OBJECT (rework r2): metres along the finger's long axis plus the
        /// object's palm-relative pose at this instant, appended to the
        /// coordinate trajectory. When the accumulated translation reaches
        /// the palm distance the phase becomes InPalm (exactly once per
        /// arrival). Only valid while the phase is OnFingertip/SlidingToPalm
        /// and the object id matches the active carry.
        /// </summary>
        public bool FeedTranslation(FingerContactHand hand, int objectId, float metresTowardsPalm,
            Vector3 palmLocalPosition, Quaternion palmLocalRotation, double time)
        {
            if (float.IsNaN(metresTowardsPalm) || float.IsInfinity(metresTowardsPalm))
                throw new ArgumentException("translation must be finite");
            if (!_carries.TryGetValue(hand, out var carry)) return false;
            if (carry.ObjectId != objectId) return false;
            if (carry.AcceptedSourceEpoch != 0) return false;
            if (carry.Phase != TransferPhase.OnFingertip && carry.Phase != TransferPhase.SlidingToPalm)
                return false;
            // Rework r3: trajectory time is strictly monotonic - a sample
            // older than (or equal to) the last ACCEPTED sample is refused.
            if (carry.Trajectory.Count > 0 && time <= carry.Trajectory[carry.Trajectory.Count - 1].TimestampS)
                return false;

            // Rework r3: the R17 canonical sample type. The caller supplies
            // the object's PALM-RELATIVE pose directly; the world poses are
            // reconstructed as palm-at-origin so TryCreate's identity and
            // finiteness validation still runs. The sample is built BEFORE
            // any state mutation: a refused sample leaves Travelled/phase
            // untouched (transactional).
            var palmPose = new TimedRigidPose(time, Vector3.zero, Quaternion.identity);
            var objectPose = new TimedRigidPose(time, palmLocalPosition, palmLocalRotation);
            if (!PalmRelativePoseSample.TryCreate(
                    "h10-101-" + hand, "sample-" + carry.Trajectory.Count,
                    sourceEpoch: carry.SourceEpoch, hand: hand, objectId: objectId,
                    objectShape: PalmObjectShape.Sphere,
                    palmPose, objectPose, timestampToleranceS: 0d,
                    out var sample))
                return false;
            return AppendSample(carry, hand, metresTowardsPalm, sample);
        }

        /// <summary>
        /// Feeds an exact Host/object pair produced by the R18 read-only
        /// accepted-observation recorder. Unlike <see cref="FeedTranslation"/>,
        /// this path does not reconstruct a palm-at-origin pose or invent a
        /// private source epoch. Travel is derived from consecutive accepted
        /// palm-relative distances and epoch changes are refused.
        /// </summary>
        public bool FeedAcceptedObservation(in AcceptedRuntimeObservation observation)
        {
            PalmRelativePoseSample sample = observation.RelativePose;
            FingerContactHand hand = observation.HandKey.Hand;
            if (!sample.Valid || sample.Hand != hand ||
                sample.ObjectId != observation.Object.ObjectId ||
                observation.HandKey.SourceRevision <= 0 ||
                sample.SourceEpoch != observation.HandKey.SourceEpoch ||
                BitConverter.DoubleToInt64Bits(sample.TimestampS) !=
                BitConverter.DoubleToInt64Bits(observation.HandKey.SourceTimestampS))
                return false;
            if (!_carries.TryGetValue(hand, out var carry) ||
                carry.ObjectId != sample.ObjectId ||
                (carry.Phase != TransferPhase.OnFingertip &&
                 carry.Phase != TransferPhase.SlidingToPalm))
                return false;
            if (carry.AcceptedSourceEpoch == 0 && carry.Trajectory.Count > 0)
                return false;
            if (carry.AcceptedSourceEpoch != 0 &&
                (carry.AcceptedSourceEpoch != observation.HandKey.SourceEpoch ||
                 carry.AcceptedRevision >= observation.HandKey.SourceRevision ||
                 !string.Equals(carry.AcceptedTargetId, observation.Object.TargetId,
                     StringComparison.Ordinal) ||
                 !string.Equals(carry.AcceptedTrackingOrigin, observation.TrackingOriginId,
                     StringComparison.Ordinal)))
                return false;
            if (carry.Trajectory.Count > 0 &&
                sample.TimestampS <= carry.Trajectory[carry.Trajectory.Count - 1].TimestampS)
                return false;

            float metresTowardsPalm = 0f;
            if (carry.Trajectory.Count > 0)
            {
                float previousDistance = carry.Trajectory[carry.Trajectory.Count - 1]
                    .PalmRelativePositionM.magnitude;
                float currentDistance = sample.PalmRelativePositionM.magnitude;
                metresTowardsPalm = Mathf.Max(0f, previousDistance - currentDistance);
            }
            carry.AcceptedSourceEpoch = observation.HandKey.SourceEpoch;
            carry.AcceptedRevision = observation.HandKey.SourceRevision;
            carry.AcceptedTargetId = observation.Object.TargetId;
            carry.AcceptedTrackingOrigin = observation.TrackingOriginId;
            return AppendSample(carry, hand, metresTowardsPalm, sample);
        }

        bool AppendSample(Carry carry, FingerContactHand hand,
                          float metresTowardsPalm,
                          in PalmRelativePoseSample sample)
        {
            carry.Travelled += Mathf.Max(0f, metresTowardsPalm);
            carry.Trajectory.Add(sample);
            if (carry.Phase == TransferPhase.OnFingertip)
            {
                carry.Phase = TransferPhase.SlidingToPalm;
                _log.Add(Entry(hand, carry.Carrier, TransferPhase.SlidingToPalm,
                    carry.Travelled, "sliding", sample.TimestampS));
            }
            if (carry.Travelled >= _palmDistanceMetres)
            {
                carry.Phase = TransferPhase.InPalm;
                _log.Add(Entry(hand, carry.Carrier, TransferPhase.InPalm,
                    carry.Travelled, "slid_to_palm", sample.TimestampS));
                return true;
            }
            return false;
        }

        /// <summary>The coordinate trajectory of the given hand's carry (rework r3, R17 sample type).</summary>
        public IReadOnlyList<PalmRelativePoseSample> TrajectoryOf(FingerContactHand hand) =>
            _carries.TryGetValue(hand, out var c) ? (IReadOnlyList<PalmRelativePoseSample>)c.Trajectory : Array.Empty<PalmRelativePoseSample>();

        /// <summary>Object id bound to the given hand's active carry, or -1.</summary>
        public int ObjectIdOf(FingerContactHand hand) =>
            _carries.TryGetValue(hand, out var c) ? c.ObjectId : -1;

        private static TransferLogEntry Entry(FingerContactHand hand, FingerContactFinger finger,
            TransferPhase phase, float travelled, string reason, double time) =>
            new TransferLogEntry
            {
                Time = time, Hand = hand, CarrierFinger = finger,
                Phase = phase, TravelledMetres = travelled, Reason = reason,
            };
    }
}
