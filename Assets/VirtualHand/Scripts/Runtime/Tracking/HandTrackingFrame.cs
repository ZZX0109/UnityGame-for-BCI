using System;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// One frame of per-hand tracking data, independent of <see cref="HandMotionFrame"/>.
    /// The fields describe what was actually measured by which sensor (wrist position,
    /// rotation, per-joint pose, and their validity) rather than the 20‑control
    /// visualisation values that HandMotionFrame carries.
    /// </summary>
    public struct HandTrackingFrame
    {
        /// <summary>Seconds since an arbitrary consistent epoch (e.g. Time.timeAsDouble).</summary>
        public double timestamp;

        /// <summary>Left or right hand.</summary>
        public SeatedHandSide side;

        /// <summary>Identifies the tracking origin (e.g. "PICO_TrackingSpace").</summary>
        public string trackingOriginId;

        // ---- wrist ----
        public Vector3 wristPosition;
        public Quaternion wristRotation;
        public bool wristPositionValid;
        public bool wristRotationValid;

        // ---- joints ----
        /// <summary>
        /// Joint poses in the same order as defined by the input source
        /// (e.g. XRHandJointID order).  Null when the source provides no
        /// per‑joint data.
        /// </summary>
        public Pose[] jointPoses;

        /// <summary>Per‑joint validity flags, same length as jointPoses.</summary>
        public bool[] jointValidity;

        // ---- declared typed payload (GLM-H07-013 rework 8) ----
        /// <summary>
        /// The 26-object payload as DECLARED by the source at the H03 seam
        /// ingress: sample i carries the official ID the source itself
        /// declared (never a positional i+1 reconstruction). Null when the
        /// frame was built without declared IDs (display-only: such frames
        /// may be filtered and displayed but never drive the rig, because
        /// the downstream bridge would have to guess IDs to convert them).
        /// </summary>
        public PublicJointSample[] declaredTypedPayload;

        // ---- meta ----
        /// <summary>"device", "replay", "manual", "mirror", "inferred".</summary>
        public string inputSource;

        /// <summary>True when this frame was derived from the opposite hand.</summary>
        public bool isMirrored;

        /// <summary>Seconds after timestamp during which the data is considered valid.</summary>
        public double validityWindow;

        /// <summary>Non‑empty when the source has changed since the previous frame.</summary>
        public string sourceSwitchReason;

        /// <summary>
        /// GLM-H07-013 rework 2: the one real consumer of the stability filter
        /// over the accepted H03 frame seam. Routes this frame's joint arrays
        /// through <see cref="TrackingStabilityFilter"/> and writes the
        /// filtered result back into the supplied destination arrays. The
        /// filter instance is per-hand state owned by the caller. Measured
        /// false means zero fresh labels: holders may display but never
        /// re-emit the held pose as new measurement.
        /// </summary>
        public bool FilterInto(TrackingStabilityFilter filter, Pose[] destPoses, bool[] destValidity)
        {
            if (filter == null) throw new ArgumentException("filter is required");
            if (jointPoses == null)
                throw new ArgumentException("the frame carries no joint array; nothing to filter");
            if (destPoses == null || destPoses.Length < jointPoses.Length)
                throw new ArgumentException("destPoses must be at least jointPoses.Length long");
            if (destValidity == null || destValidity.Length < jointPoses.Length)
                throw new ArgumentException("destValidity must be at least jointPoses.Length long");

            // dt is the caller's contract: negative/NaN is rejected by the
            // filter itself, never silently substituted with a nominal rate.
            double dt = lastDt;

            var positionList = new Vector3[jointPoses.Length];
            var rotationList = new Quaternion[jointPoses.Length];
            for (int i = 0; i < jointPoses.Length; i++)
            {
                positionList[i] = jointPoses[i].position;
                rotationList[i] = jointPoses[i].rotation;
            }

            // Route through the ROTATION path (ProcessWithRotations calls
            // Process internally and also filters orientations with q-sign
            // continuity) — the position-only path bypasses the new rotation
            // semantics and was the round-2 divergence.
            var output = filter.ProcessWithRotations(positionList, rotationList, jointValidity, dt);
            bool measured = output.Measured;

            int bound = Math.Min(destPoses.Length, jointPoses.Length);
            for (int i = 0; i < bound; i++)
            {
                destPoses[i] = new Pose(filter.FilteredPosition(i), filter.FilteredRotation(i));
                // zero fresh labels during loss; per-joint validity otherwise
                destValidity[i] = measured
                    && jointValidity != null && i < jointValidity.Length && jointValidity[i];
            }
            return measured;
        }

        /// <summary>Caller-set dt for the next FilterInto (seconds); must be a finite positive number.</summary>
        public double lastDt;

        public bool AnyValid
        {
            get
            {
                if (wristPositionValid || wristRotationValid)
                    return true;
                if (jointValidity != null)
                    for (int i = 0; i < jointValidity.Length; i++)
                        if (jointValidity[i]) return true;
                return false;
            }
        }

        public bool AnyJointValid
        {
            get
            {
                if (jointValidity == null) return false;
                for (int i = 0; i < jointValidity.Length; i++)
                    if (jointValidity[i]) return true;
                return false;
            }
        }

        /// <summary>
        /// GLM-H02-021 (merged via rework 7): a real production consumer of
        /// the layout bridge — the frame's 26-object public payload is
        /// converted into the legacy 27-slot table ONLY through the checked
        /// JointLayoutBridge, with this frame's own inputSource as per-sample
        /// provenance. Fails typed without touching the destination.
        /// </summary>
        public bool TryGetLegacyJointTable(PublicJointSample[] legacySlots, out string errorCode)
        {
            var payload = new PublicJointSample[JointLayoutBridge.PublicCount];
            for (int i = 0; i < payload.Length; i++)
            {
                bool valid = jointValidity != null && i < jointValidity.Length && jointValidity[i];
                payload[i] = new PublicJointSample(
                    (TrackedJoint)(i + 1),
                    jointPoses != null && i < jointPoses.Length ? jointPoses[i] : default,
                    valid,
                    inputSource ?? "unknown");
            }

            var check = JointLayoutBridge.ToLegacySlots(payload, legacySlots);
            errorCode = check.Ok ? null : check.Code;
            return check.Ok;
        }
    }
}