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
    /// official XR Hands 1.4.3 layout fixed in GLM-H02-003.
    /// Real XR package and device capability remain BLOCKED/UNVERIFIED.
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
        /// The live typed provider requires exactly 26 samples in official
        /// ID-minus-one order. Missing measurements must occupy their canonical
        /// slot with IsValid=false; this preserves a valid typed payload so the
        /// retargeter can use remaining valid segments and fall back when data
        /// is insufficient. Null, short, or long arrays and invalid, duplicate,
        /// or misordered IDs may still produce diagnostic pose/validity tables,
        /// but the live typed provider refuses them. Wrist pose and validity
        /// come from the Wrist=1 sample. The returned frame is a pure snapshot;
        /// HandTrackingFrame public fields are not modified.
        /// </summary>
        public static HandTrackingFrame BuildFrame(
            Neuralife.VirtualHand.SeatedHandSide side,
            TrackedJointSample[] samples,
            double timestamp,
            string trackingOriginId,
            string inputSource)
        {
            var frame = new HandTrackingFrame
            {
                timestamp = timestamp,
                side = side,
                trackingOriginId = trackingOriginId ?? string.Empty,
                jointPoses = new Pose[JointCount],
                jointValidity = new bool[JointCount],
                declaredTypedPayload = new PublicJointSample[JointCount],
                inputSource = inputSource ?? string.Empty,
                isMirrored = false,
                validityWindow = 0.25,
                sourceSwitchReason = string.Empty,
                wristPosition = Vector3.zero,
                wristRotation = Quaternion.identity,
                wristPositionValid = false,
                wristRotationValid = false,
            };

            // Null is rejected outright; per-joint invalidity is expressed
            // through jointValidity, never by discarding the whole frame.
            if (samples == null || samples.Length != JointCount)
                frame.declaredTypedPayload = null;
            if (samples == null)
                return frame;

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
            return frame;
        }
    }
}
