using System;
using System.Collections.Generic;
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
    /// One coordinate sample of the object's pose during a transfer (rework
    /// r2): palm-relative position (metres) and palm-relative rotation
    /// (quaternion), stamped with the shared monotonic clock.
    /// </summary>
    public struct TransferPoseSample
    {
        public double Time;
        public int ObjectId;
        public Vector3 PalmLocalPosition;
        public Quaternion PalmLocalRotation;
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
            /// <summary>Rework r2: palm-relative coordinate trajectory of the object.</summary>
            public List<TransferPoseSample> Trajectory = new List<TransferPoseSample>();
        }

        private readonly Dictionary<FingerContactHand, Carry> _carries =
            new Dictionary<FingerContactHand, Carry>();

        private readonly List<TransferLogEntry> _log = new List<TransferLogEntry>();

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
                    Trajectory =
                    {
                        new TransferPoseSample
                        {
                            Time = e.Time, ObjectId = e.ObjectId,
                            PalmLocalPosition = e.Point,
                            PalmLocalRotation = Quaternion.identity,
                        }
                    },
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
            if (carry.Phase != TransferPhase.OnFingertip && carry.Phase != TransferPhase.SlidingToPalm)
                return false;

            carry.Travelled += Mathf.Max(0f, metresTowardsPalm);
            carry.Trajectory.Add(new TransferPoseSample
            {
                Time = time, ObjectId = objectId,
                PalmLocalPosition = palmLocalPosition,
                PalmLocalRotation = palmLocalRotation,
            });
            if (carry.Phase == TransferPhase.OnFingertip)
            {
                carry.Phase = TransferPhase.SlidingToPalm;
                _log.Add(Entry(hand, carry.Carrier, TransferPhase.SlidingToPalm, carry.Travelled, "sliding", time));
            }
            if (carry.Travelled >= _palmDistanceMetres)
            {
                carry.Phase = TransferPhase.InPalm;
                _log.Add(Entry(hand, carry.Carrier, TransferPhase.InPalm, carry.Travelled, "slid_to_palm", time));
                return true;
            }
            return false;
        }

        /// <summary>The coordinate trajectory of the given hand's carry (rework r2).</summary>
        public IReadOnlyList<TransferPoseSample> TrajectoryOf(FingerContactHand hand) =>
            _carries.TryGetValue(hand, out var c) ? (IReadOnlyList<TransferPoseSample>)c.Trajectory : Array.Empty<TransferPoseSample>();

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
