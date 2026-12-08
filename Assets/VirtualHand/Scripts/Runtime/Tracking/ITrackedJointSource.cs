using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// One per-joint input sample expressed with official XR Hands joint ids
    /// (1..26, Wrist=1, Palm=2). Used with <see cref="ITrackedJointSource"/>
    /// so test fakes and native XR Hands adapters feed the provider through
    /// the same validated ingress.
    /// </summary>
    public struct TrackedJointSample
    {
        /// <summary>Official joint id (Wrist=1, Palm=2, ..., LittleTip=26). Invalid=0/EndMarker=27/out-of-range are rejected by the seam.</summary>
        public int JointId;

        /// <summary>Joint pose in the source-declared tracking-origin-local frame.</summary>
        public Pose Pose;

        /// <summary>Per-joint validity as declared by the source.</summary>
        public bool IsValid;
    }

    /// <summary>
    /// Injectable seam between hand-tracking sources and the pose provider.
    /// A fake implementation backs the EditMode tests, and the native XR
    /// Hands adapter implements this same seam for device data.
    /// </summary>
    public interface ITrackedJointSource
    {
        /// <summary>Monotonic seconds timestamp of the latest available data.</summary>
        double Timestamp { get; }

        /// <summary>True while the source keeps producing frames (e.g. subsystem running).</summary>
        bool IsRunning { get; }

        /// <summary>
        /// Tracking-origin identifier the source itself declares (frame
        /// provenance). The consumer must pass it through verbatim and never
        /// substitute a hardcoded value.
        /// </summary>
        string TrackingOriginId { get; }

        /// <summary>
        /// Input-source label the source itself declares (frame provenance).
        /// A device estimate may only appear here when this source actually
        /// declares one; synthetic fakes must declare a non-device label.
        /// </summary>
        string InputSource { get; }

        /// <summary>
        /// Try to take the latest joint data for one hand.
        /// Returns false when the source has stopped or has no newer data.
        /// On true, <paramref name="samples"/> contains exactly 26 entries
        /// indexed by official joint id minus one (index 0 = Wrist ... 25 = LittleTip);
        /// entries for missing joints carry IsValid = false. The provider
        /// consumes the array synchronously and copies its values, so an
        /// implementation should reuse one fixed array per hand rather than
        /// allocate a new array for every poll.
        /// </summary>
        bool TryGetJoints(Neuralife.VirtualHand.SeatedHandSide side, out TrackedJointSample[] samples);
    }

    /// <summary>
    /// Optional per-hand measurement time for sources whose hands can update
    /// asynchronously. The timestamp is monotonic seconds in the source's
    /// declared clock domain and belongs only to the requested side.
    /// </summary>
    public interface ITrackedJointPerSideTimestampSource : ITrackedJointSource
    {
        double GetSourceTimestamp(SeatedHandSide side);
    }

    /// <summary>
    /// Optional source-owned sequence for each side. A returned value identifies
    /// the latest sample for that side and increases strictly for the source
    /// lifetime; if it resets, the source must also provide and advance an epoch.
    /// Return false when the source has no sequence; never synthesize one from
    /// an observation or router revision.
    /// </summary>
    public interface ITrackedJointSequenceSource : ITrackedJointSource
    {
        /// <summary>Read the sequence attached to the latest source frame for one side.</summary>
        bool TryGetSourceSequence(SeatedHandSide side, out long sequence);
    }

    /// <summary>Optional explicit restart/relocalization generation, independent for each hand.</summary>
    public interface ITrackedJointEpochSource : ITrackedJointSource
    {
        /// <summary>
        /// Non-negative generation of the most recent per-side read, including reads with no sample.
        /// Increment on a trusted restart/relocalization before returning its new data.
        /// </summary>
        long GetSourceEpoch(SeatedHandSide side);
    }
}
