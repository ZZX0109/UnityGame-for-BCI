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
    public sealed class SyntheticHandFrameProducer : MonoBehaviour, ITrackedJointSource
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

        // ---- GLM-H07-013 rework 7: the same producer as an H03 SOURCE ----

        double _sourceTimestamp;
        TrackedJointSample[] _sourceLeft, _sourceRight;
        bool _leftConsumed, _rightConsumed;

        /// <summary>
        /// rework 7: the producer exposed as an injectable H03 source, so a
        /// host can wire provider.SetSource(producer) and the provider's
        /// UpdateFromSource pulls REAL production data through the accepted
        /// seam — no test fixture is involved on that path.
        /// </summary>
        public double Timestamp => _sourceTimestamp;
        public bool IsRunning => enabled && _sourceLeft != null;
        public string TrackingOriginId => provenance;
        public string InputSource => provenance;

        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
        {
            // the H03 seam contract: per-side buffers, each produced frame
            // pulled exactly once; subsequent pulls report "no newer data"
            bool consumed;
            TrackedJointSample[] buffer;
            if (side == SeatedHandSide.Left) { consumed = _leftConsumed; buffer = _sourceLeft; }
            else { consumed = _rightConsumed; buffer = _sourceRight; }

            if (buffer == null || consumed)
            {
                samples = null;
                return false;
            }
            if (side == SeatedHandSide.Left) _leftConsumed = true;
            else _rightConsumed = true;
            samples = buffer;
            return true;
        }

        /// <summary>
        /// rework 8: emit one frame for the DECLARED side both ways — into
        /// the checked typed ingress (as Step always did, right sink) and
        /// into that side's H03 source seam buffer that UpdateFromSource
        /// pulls. One producer, one data path, two consumers; the host pump
        /// drives the seam side per tick, and both sides can be exercised
        /// independently.
        /// Returns whether the typed ingress accepted the payload.
        /// </summary>
        public bool StepSource(SeatedHandSide side, Vector3 wristPosition, Quaternion wristRotation)
        {
            bool accepted = Step(wristPosition, wristRotation);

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

            var samples = new TrackedJointSample[JointLayoutBridge.PublicCount];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = new TrackedJointSample
                {
                    JointId = i + 1,
                    Pose = poses[i],
                    IsValid = syntheticJointValidity == null
                        || (i < syntheticJointValidity.Length && syntheticJointValidity[i]),
                };
            }
            _sourceTimestamp += 1.0 / 90.0;
            if (side == SeatedHandSide.Left) { _sourceLeft = samples; _leftConsumed = false; }
            else { _sourceRight = samples; _rightConsumed = false; }
            return accepted;
        }
    }
}
