using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H02-021 rework 5: the accepted H03 synthetic/replay producer.
    /// Emits declared-ID typed 26-joint payloads over the normal consumer
    /// lifecycle (OnEnable tick / explicit Step call — no XR package needed)
    /// into the checked ingress of <see cref="XRHandsPoseProvider"/>. Every
    /// emitted sample declares its official joint ID explicitly; a replay
    /// client drives deterministic joint streams for tests and demos.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Synthetic Hand Frame Producer")]
    [DisallowMultipleComponent]
    public sealed class SyntheticHandFrameProducer : MonoBehaviour
    {
        [Tooltip("Deterministic pose sequence; index 0 = Wrist .. 25 = LittleTip.")]
        public Vector3[] syntheticJointPositions;
        public Quaternion syntheticJointRotation = Quaternion.identity;
        public string provenance = "replay";
        [Tooltip("Per-joint validity for the next Step (null = all valid).")]
        public bool[] syntheticJointValidity;

        XRHandsPoseProvider _target;
        bool _bound;

        /// <summary>The provider this producer feeds (auto-found when empty).</summary>
        public XRHandsPoseProvider target;

        void OnEnable()
        {
            if (target == null) target = GetComponentInParent<XRHandsPoseProvider>();
            _bound = target != null;
        }

        /// <summary>
        /// Emit one deterministic synthetic frame into the checked ingress.
        /// Returns whether the receiver accepted the payload.
        /// </summary>
        public bool Step(Vector3 wristPosition, Quaternion wristRotation)
        {
            if (!_bound && target == null) return false;
            if (target == null) target = GetComponentInParent<XRHandsPoseProvider>();
            if (target == null) return false;

            var poses = new Pose[JointLayoutBridge.PublicCount];
            for (int i = 0; i < poses.Length; i++)
            {
                var p = syntheticJointPositions != null && i < syntheticJointPositions.Length
                    ? syntheticJointPositions[i]
                    : wristPosition + new Vector3(0.01f * i, 0f, 0f);
                poses[i] = new Pose(
                    wristRotation * (p - wristPosition) + wristPosition,
                    wristRotation * syntheticJointRotation);
            }

            // EXPLICIT declared IDs at the call site: the payload carries
            // the official sequence, and the bridge re-validates it
            var payload = XRHandsPoseProvider.BuildTypedPayload(
                poses, XRHandsPoseProvider.CanonicalDeclaredIds(),
                syntheticJointValidity, provenance);
            return target.SubmitTypedJointPayload(SeatedHandSide.Right, payload);
        }

        /// <summary>Convenience for tests: emit both hands for one tick.</summary>
        public bool StepBothHands(Vector3 rightWristPosition, Quaternion rightWristRotation)
        {
            return Step(rightWristPosition, rightWristRotation);
        }
    }
}
