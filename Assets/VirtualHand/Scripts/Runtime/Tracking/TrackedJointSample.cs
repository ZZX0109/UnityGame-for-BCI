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
            return BuildFrame(side, samples, timestamp, trackingOriginId, inputSource, string.Empty);
        }

        /// <summary>
        /// GLM-H07-013 rework 11: the explicit H03 seam switch marker —
        /// <paramref name="sourceSwitchReason"/> is carried VERBATIM into the
        /// frame. A non-empty text is the distinguishable switch declaration;
        /// the empty default is the ordinary-frame (end-of-segment) marker,
        /// so every pre-existing caller is unchanged.
        /// </summary>
        public static HandTrackingFrame BuildFrame(
            Neuralife.VirtualHand.SeatedHandSide side,
            TrackedJointSample[] samples,
            double timestamp,
            string trackingOriginId,
            string inputSource,
            string sourceSwitchReason)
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
                sourceSwitchReason = sourceSwitchReason ?? string.Empty,
                wristPosition = Vector3.zero,
                wristRotation = Quaternion.identity,
                wristPositionValid = false,
                wristRotationValid = false,
            };

            // Null is rejected outright; per-joint invalidity is expressed
            // through jointValidity, never by discarding the whole frame.
            if (samples == null)
            {
                frame.declaredTypedPayload = null;
                return frame;
            }

            for (int i = 0; i < samples.Length; i++)
            {
                var s = samples[i];
                if (!TryGetJointIndex(s.JointId, out int idx))
                    continue; // Invalid=0 / EndMarker=27 / negative / out-of-range: rejected, stays invalid

                frame.jointPoses[idx] = s.Pose;
                frame.jointValidity[idx] = s.IsValid;

                // rework 8: the declared payload keeps the ID THE SOURCE
                // DECLARED — downstream never reconstructs IDs from position;
                // a rejected (sentinel/out-of-range) id leaves its slot null,
                // which the layout bridge refuses (fail closed).
                frame.declaredTypedPayload[idx] = new PublicJointSample(
                    (TrackedJoint)s.JointId, s.Pose, s.IsValid,
                    inputSource ?? string.Empty);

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
