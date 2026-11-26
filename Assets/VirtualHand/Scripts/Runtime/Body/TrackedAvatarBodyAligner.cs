using UnityEngine;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>
    /// Keeps a first-person avatar's eye anchor on the tracked headset while keeping
    /// the avatar upright. Apply this before arm tracking so solved wrists stay in
    /// the same world frame as the body.
    /// </summary>
    [DefaultExecutionOrder(-8000)]
    [DisallowMultipleComponent]
    public sealed class TrackedAvatarBodyAligner : MonoBehaviour
    {
        [Tooltip("Tracked HMD camera transform.")]
        public Transform headset;

        [Tooltip("Avatar eye-center anchor, usually BodyRoot/EyeCenter.")]
        public Transform avatarEyeAnchor;

        [Tooltip("Rotate the avatar upright to face the headset's horizontal heading.")]
        public bool followHeadYaw = true;

        public Vector3 LastEyeOffsetBeforeCorrectionMeters { get; private set; }
        public Vector3 LastRootCorrectionMeters { get; private set; }
        public float LastYawCorrectionDegrees { get; private set; }
        public Vector3 LastEyeResidualMeters { get; private set; }
        public float LastYawResidualDegrees { get; private set; }
        public bool HasAligned { get; private set; }

        bool _reportedInitialAlignment;

        /// <summary>Connects the current headset and avatar eye anchor and aligns immediately.</summary>
        public bool Bind(Transform trackedHeadset, Transform eyeAnchor)
        {
            headset = trackedHeadset;
            avatarEyeAnchor = eyeAnchor;
            _reportedInitialAlignment = false;
            return AlignNow();
        }

        void Update()
        {
            AlignNow();
        }

        /// <summary>
        /// Applies upright yaw, then translates the avatar root so the eye anchor
        /// meets the current HMD position. Call before solving wrists for a hand frame.
        /// </summary>
        public bool AlignNow()
        {
            if (!headset || !avatarEyeAnchor || headset == transform || avatarEyeAnchor == transform ||
                headset.IsChildOf(transform))
                return false;

            Vector3 headPosition = headset.position;
            Vector3 headForward = Vector3.ProjectOnPlane(headset.forward, Vector3.up);
            if (headForward.sqrMagnitude < 1e-8f)
                headForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (headForward.sqrMagnitude < 1e-8f)
                headForward = Vector3.forward;
            headForward.Normalize();

            LastEyeOffsetBeforeCorrectionMeters = headPosition - avatarEyeAnchor.position;
            float currentYaw = transform.rotation.eulerAngles.y;
            float targetYaw = Quaternion.LookRotation(headForward, Vector3.up).eulerAngles.y;
            LastYawCorrectionDegrees = followHeadYaw
                ? Mathf.DeltaAngle(currentYaw, targetYaw)
                : 0f;

            if (followHeadYaw)
                transform.rotation = Quaternion.Euler(0f, targetYaw, 0f);

            Vector3 rootBefore = transform.position;
            transform.position += headPosition - avatarEyeAnchor.position;
            LastRootCorrectionMeters = transform.position - rootBefore;
            LastEyeResidualMeters = headset.position - avatarEyeAnchor.position;
            Vector3 avatarForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            LastYawResidualDegrees = followHeadYaw && avatarForward.sqrMagnitude > 1e-8f
                ? Vector3.Angle(headForward, avatarForward.normalized)
                : 0f;
            HasAligned = true;

            if (!_reportedInitialAlignment)
            {
                _reportedInitialAlignment = true;
                Debug.LogFormat(
                    "[TrackedAvatarBodyAligner] eye offset before=({0:F3},{1:F3},{2:F3})m; " +
                    "root correction=({3:F3},{4:F3},{5:F3})m; yaw correction={6:F1}deg; " +
                    "eye residual after=({7:F4},{8:F4},{9:F4})m; yaw residual={10:F2}deg.",
                    LastEyeOffsetBeforeCorrectionMeters.x,
                    LastEyeOffsetBeforeCorrectionMeters.y,
                    LastEyeOffsetBeforeCorrectionMeters.z,
                    LastRootCorrectionMeters.x,
                    LastRootCorrectionMeters.y,
                    LastRootCorrectionMeters.z,
                    LastYawCorrectionDegrees,
                    LastEyeResidualMeters.x,
                    LastEyeResidualMeters.y,
                    LastEyeResidualMeters.z,
                    LastYawResidualDegrees);
            }

            return true;
        }
    }
}
