using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// One per-joint input sample expressed with official XR Hands joint ids
    /// (1..26, Wrist=1, Palm=2). Used with <see cref="ITrackedJointSource"/>
    /// so a test fake — or later a real XR Hands adapter — can feed the
    /// provider without installing the package.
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
    /// A fake implementation backs the EditMode tests; a future real XR Hands
    /// adapter would implement the same seam. Nothing here claims device or
    /// package capability that is not actually installed.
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
        /// entries for missing joints carry IsValid = false.
        /// </summary>
        bool TryGetJoints(Neuralife.VirtualHand.SeatedHandSide side, out TrackedJointSample[] samples);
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

    /// <summary>
    /// Optional software/replay control pose carried alongside a legal joint
    /// frame. Hardware sources continue through joint retargeting; an opted-in
    /// software source can exercise the same 20 native rig channels directly
    /// without fabricating joint angles and retargeting them back again.
    /// </summary>
    public interface ITrackedHandControlPoseSource
    {
        /// <summary>Copy one finite normalized 20-channel pose into destination.</summary>
        bool TryGetControlPose(SeatedHandSide side, float[] destination);
    }
}
