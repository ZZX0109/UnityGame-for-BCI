using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// Package-free seam helpers: explicit official-ID conversion and
    /// 26-joint frame assembly for <see cref="ITrackedJointSource"/> producers.
    ///
    /// Invalid=0, EndMarker=27, negative and out-of-range ids are rejected
    /// (never silently aliased). Wrist=1 and Palm=2 semantics follow the
    /// official XR Hands joint-ID contract. Native runtime/device behavior
    /// still requires an OpenXR loader, enabled hand-tracking feature and run.
    /// </summary>
    public static class TrackedJointSourceSeam
    {
        /// <summary>Official joint id count (1..26).</summary>
        public const int JointCount = 26;

        /// <summary>
        /// Convert an official joint id (1..26) to a zero-based storage index.
        /// Returns false for Invalid=0, EndMarker=27, negative and any
        /// out-of-range value — no sentinel is ever accepted.
        /// </summary>
        public static bool TryGetJointIndex(int officialId, out int index)
        {
            if (officialId < HandJointRetargeter.FirstRealJointId
                || officialId > HandJointRetargeter.LastRealJointId)
            {
                index = -1;
                return false;
            }
            index = officialId - HandJointRetargeter.FirstRealJointId;
            return true;
        }

        /// <summary>
        /// Assemble a <see cref="HandTrackingFrame"/> from source samples.
        /// Samples carry official ids (1..26); anything else is rejected and
        /// the corresponding joint is marked invalid. A null sample array is
        /// rejected outright; a short array (missing joints) or an array with
        /// extra sentinel entries only degrades the affected joints — it never
        /// discards the whole frame. Wrist pose and validity are taken from
        /// the Wrist=1 sample. The returned frame is a pure snapshot —
        /// HandTrackingFrame public fields are not modified.
        /// </summary>
        public static HandTrackingFrame BuildFrame(
            Neuralife.VirtualHand.SeatedHandSide side,
            TrackedJointSample[] samples,
            double timestamp,
            string trackingOriginId,
            string inputSource)
        {
            var frame = default(HandTrackingFrame);
            BuildFrameInto(ref frame, side, samples, timestamp, trackingOriginId, inputSource);
            return frame;
        }

        /// <summary>
        /// Assemble into caller-owned frame buffers. Existing arrays of the
        /// expected sizes are cleared and reused; the caller must not retain
        /// this frame as an immutable snapshot across later calls. Use
        /// <see cref="BuildFrame"/> when a fresh, independently owned snapshot
        /// is required.
        /// </summary>
        public static void BuildFrameInto(
            ref HandTrackingFrame frame,
            Neuralife.VirtualHand.SeatedHandSide side,
            TrackedJointSample[] samples,
            double timestamp,
            string trackingOriginId,
            string inputSource)
        {
            if (frame.jointPoses == null || frame.jointPoses.Length != JointCount)
                frame.jointPoses = new Pose[JointCount];
            else
                Array.Clear(frame.jointPoses, 0, frame.jointPoses.Length);

            if (frame.jointValidity == null || frame.jointValidity.Length != JointCount)
                frame.jointValidity = new bool[JointCount];
            else
                Array.Clear(frame.jointValidity, 0, frame.jointValidity.Length);

            if (samples != null && samples.Length == JointCount)
            {
                if (frame.declaredTypedPayload == null ||
                    frame.declaredTypedPayload.Length != JointCount)
                    frame.declaredTypedPayload = new PublicJointSample[JointCount];
                else
                    Array.Clear(frame.declaredTypedPayload, 0, frame.declaredTypedPayload.Length);
            }
            else
            {
                frame.declaredTypedPayload = null;
            }

            frame.timestamp = timestamp;
            frame.side = side;
            frame.trackingOriginId = trackingOriginId ?? string.Empty;
            frame.inputSource = inputSource ?? string.Empty;
            frame.isMirrored = false;
            frame.validityWindow = 0.25;
            frame.sourceSwitchReason = string.Empty;
            frame.wristPosition = Vector3.zero;
            frame.wristRotation = Quaternion.identity;
            frame.wristPositionValid = false;
            frame.wristRotationValid = false;

            // Null is rejected outright; per-joint invalidity is expressed
            // through jointValidity, never by discarding the whole frame.
            if (samples == null)
                return;

            // Null is rejected outright; a short or extended array degrades
            // the typed payload but still records any real IDs it contains.
            for (int i = 0; i < samples.Length; i++)
            {
                var s = samples[i];
                if (!TryGetJointIndex(s.JointId, out int idx))
                    continue; // Invalid=0 / EndMarker=27 / negative / out-of-range: rejected, stays invalid

                frame.jointPoses[idx] = s.Pose;
                frame.jointValidity[idx] = s.IsValid;

                // The declared payload remains in source order. Only the diagnostic
                // pose table above is indexed by ID; the bridge detects corrupt ordering.
                if (frame.declaredTypedPayload != null)
                    frame.declaredTypedPayload[i] = new PublicJointSample(
                        (TrackedJoint)s.JointId, s.Pose, s.IsValid, frame.inputSource);

                if (s.JointId == HandJointRetargeter.FirstRealJointId) // Wrist=1
                {
                    frame.wristPosition = s.Pose.position;
                    frame.wristRotation = s.Pose.rotation;
                    frame.wristPositionValid = s.IsValid;
                    frame.wristRotationValid = s.IsValid;
                }
            }
        }
    }
}
