using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>
    /// Identifies which hand a contact sample or event belongs to.
    /// Left/right identity is orthogonal to finger identity.
    /// </summary>
    public enum FingerContactHand
    {
        Left = 0,
        Right = 1,
    }

    /// <summary>
    /// Identifies which finger of a hand a contact sample or event belongs to.
    /// Ten-finger coverage = 5 finger identities × 2 hands.
    /// </summary>
    public enum FingerContactFinger
    {
        Thumb = 0,
        Index = 1,
        Middle = 2,
        Ring = 3,
        Little = 4,
    }

    /// <summary>
    /// Provenance of a contact decision. Sources are kept distinct so consumers
    /// never mistake an engine collision report for an externally measured force
    /// or grip truth. This type carries no claim about physical force magnitude.
    /// </summary>
    public enum FingerContactTruthSource
    {
        /// <summary>Contact decided by the engine collision/proximity query in this caller-declared frame.</summary>
        EngineCollision = 0,

        /// <summary>Contact decided by an external measurement feed declared trustworthy by the caller.</summary>
        ExternalTruth = 1,

        /// <summary>Contact inferred by software from indirect signals (e.g. proximity heuristics).</summary>
        InferredContact = 2,
    }

    /// <summary>Inferred skin location. This never upgrades contact truth or force provenance.</summary>
    public enum FingerContactRegion
    {
        Unknown = 0,
        Tip = 1,
        Pad = 2,
        Side = 3,
        DistalPhalanx = 4,
        MiddlePhalanx = 5,
        ProximalPhalanx = 6,
        Palm = 7,
    }

    /// <summary>
    /// The five generic contact event kinds. Down/Up/Cancel are edge-triggered;
    /// Contact is the first raw detection notice before debounce confirmation;
    /// Held is the per-timestamp continuation notice.
    /// </summary>
    public enum FingerContactEventType
    {
        /// <summary>Raw contact first detected (enter threshold crossed); debounce confirmation still pending.</summary>
        Contact = 0,

        /// <summary>Contact confirmed after debounce. At most one Down per (hand, finger, object) episode.</summary>
        Down = 1,

        /// <summary>Contact continues; raised at most once per timestamp per finger.</summary>
        Held = 2,

        /// <summary>Contact ended through the confirmed exit path (exit threshold or object switch).</summary>
        Up = 3,

        /// <summary>Contact ended because tracking was lost or the hand was explicitly cancelled. Never a fabricated Up.</summary>
        Cancel = 4,
    }

    /// <summary>
    /// A single input sample for one (hand, finger) pair. Coordinates are caller-declared;
    /// signed distance uses metres (negative = inside contact zone); time is monotonic seconds.
    /// </summary>
    public struct FingerContactSample
    {
        public FingerContactHand Hand;
        public FingerContactFinger Finger;
        /// <summary>Caller-defined object identity (non-keyboard, e.g. plane or sphere fixture id).</summary>
        public int ObjectId;
        /// <summary>Signed distance in metres; negative values are inside the contact zone.</summary>
        public float SignedDistance;
        /// <summary>Contact point in the caller-declared frame.</summary>
        public Vector3 Point;
        /// <summary>Contact normal, expected normalized, in the caller-declared frame.</summary>
        public Vector3 Normal;
        /// <summary>Monotonic sample time in seconds (same clock across both hands).</summary>
        public double Time;
        /// <summary>False means tracking for this finger was lost for this sample.</summary>
        public bool Valid;
        public FingerContactTruthSource TruthSource;
        /// <summary>Optional inferred skin location; legacy samples default to Unknown.</summary>
        public FingerContactRegion Region;
    }

    /// <summary>
    /// An emitted generic contact event with explicit provenance and a globally
    /// monotonic sequence number that makes cross-hand event order unambiguous.
    /// </summary>
    /// <summary>Typed reason for a Cancel event (differential contract: OBJECT_SWITCH mirrors DS-H08-001).</summary>
    public enum FingerContactCancelReason
    {
        /// <summary>Tracking loss or out-of-band cancellation; no object switch involved.</summary>
        None = 0,
        /// <summary>The finger moved to a different object id; the old episode is cancelled, not released.</summary>
        ObjectSwitch = 1,
    }

    public struct FingerContactEvent
    {
        public FingerContactEventType Type;
        public FingerContactHand Hand;
        public FingerContactFinger Finger;
        public int ObjectId;
        public Vector3 Point;
        public Vector3 Normal;
        public double Time;
        /// <summary>Globally monotonic sequence (1-based); defines exact event order.</summary>
        public ulong Sequence;
        public FingerContactTruthSource TruthSource;
        /// <summary>Typed cancel reason; None for non-Cancel events.</summary>
        public FingerContactCancelReason CancelReason;
        /// <summary>Episode skin location; Unknown for legacy traces.</summary>
        public FingerContactRegion Region;
    }
}
