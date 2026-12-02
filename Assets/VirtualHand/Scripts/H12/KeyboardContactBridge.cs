using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 8): the SCENE's authorized-contact consumer,
    /// driven by PER-DIGIT canonical joint frames. The bridge reads an
    /// <see cref="ITrackedJointSource"/> (the same injectable seam the Host
    /// pose pipeline uses; a test fake or a real XR Hands adapter both
    /// implement it), extracts each intended fingertip's joint pose
    /// (ThumbTip=6, IndexTip=11, MiddleTip=16, RingTip=21, LittleTip=26),
    /// checks per-joint VALIDITY, converts the tip position into the
    /// board-local space and probes the canonical 19 mm seam. A tip that
    /// enters a key's half-open extent is a typed Down; leaving it is the
    /// matching Up. Host authorization is preserved: the bridge refuses
    /// everything while <c>hostAuthorized</c> is false (the Host's trust
    /// gate), and per-joint invalidity is a typed miss — never a
    /// fabricated press. No live XR/device input is claimed.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Keyboard Contact Bridge")]
    [DisallowMultipleComponent]
    public sealed class KeyboardContactBridge : MonoBehaviour
    {
        [Tooltip("Per-joint tracked source (same seam the Host pose pipeline consumes).")]
        public ITrackedJointSource jointSource;

        [Tooltip("Which hand the source provides (drives the joint ids).")]
        public SeatedHandSide side = SeatedHandSide.Left;

        [Tooltip("Authorized-contact ingress consuming the positioned probes.")]
        public KeyboardContactIngress ingress;

        [Tooltip("Host trust gate: everything is refused while false.")]
        public bool hostAuthorized;

        [Tooltip("Contact depth (metres, board-local z) at which a tip counts as pressed.")]
        public float pressDepthMeters = 0.005f;

        /// <summary>The five intended fingertips with their canonical joint ids.</summary>
        public static readonly TrackedJoint[] TipJoints =
        {
            TrackedJoint.ThumbTip, TrackedJoint.IndexTip, TrackedJoint.MiddleTip,
            TrackedJoint.RingTip, TrackedJoint.LittleTip,
        };

        private long _episodeId;
        private readonly Dictionary<KeyboardLab.Finger, long> _liveEpisodes =
            new Dictionary<KeyboardLab.Finger, long>();
        private int _invalidJointSkips;

        /// <summary>Probes skipped because the joint sample was invalid (typed diagnostics).</summary>
        public int InvalidJointSkips { get { return _invalidJointSkips; } }

        private void Awake()
        {
            if (ingress == null)
                ingress = GetComponent<KeyboardContactIngress>();
        }

        /// <summary>
        /// Consumes one canonical 26-joint frame. For every intended
        /// fingertip: an invalid sample is a typed skip; a valid tip whose
        /// board-local point classifies onto a key opens (or continues) an
        /// episode for that finger; a tip that leaves the extent (or stops
        /// being valid) closes its open episode with the matching Up.
        /// Deterministic: the same frame always yields the same decisions.
        /// </summary>
        public void ConsumeJointFrame()
        {
            if (ingress == null) return;
            if (!hostAuthorized) return; // Host trust gate

            for (int i = 0; i < TipJoints.Length; i++)
            {
                var finger = (KeyboardLab.Finger)i;
                TrackedJointSample sample = default;
                if (!TryGetTip(TipJoints[i], out sample))
                {
                    _invalidJointSkips++;
                    CloseEpisode(finger); // a tip that stops being valid lifts
                    continue;
                }

                Vector3 boardLocal = BoardLocalOf(sample.Pose.position);
                bool pressed =
                    VirtualKeyboardGeometry.TryGetCandidate(
                        boardLocal.x, boardLocal.y, boardLocal.z, out var candidate)
                    && boardLocal.z <= pressDepthMeters;

                long live;
                bool isOpen = _liveEpisodes.TryGetValue(finger, out live);

                if (pressed && !isOpen)
                {
                    long id = ++_episodeId;
                    _liveEpisodes[finger] = id;
                    ingress.HandleContactDown(id, finger, candidate.Key, boardLocal);
                }
                else if (!pressed && isOpen)
                {
                    CloseEpisode(finger);
                }
            }
        }

        private bool TryGetTip(TrackedJoint joint, out TrackedJointSample sample)
        {
            sample = default;
            TrackedJointSample[] samples;
            if (jointSource == null || !jointSource.TryGetJoints(side, out samples))
                return false;
            int idx;
            if (!TrackedJointSourceSeam.TryGetJointIndex((int)joint, out idx) || idx >= samples.Length)
                return false;
            sample = samples[idx];
            return sample.IsValid;
        }

        private Vector3 BoardLocalOf(Vector3 world)
        {
            var local = transform.InverseTransformPoint(world);
            return new Vector3(local.x, local.y, local.z);
        }

        private void CloseEpisode(KeyboardLab.Finger finger)
        {
            long live;
            if (_liveEpisodes.TryGetValue(finger, out live))
            {
                _liveEpisodes.Remove(finger);
                ingress.HandleContactUp(live, finger);
            }
        }
    }
}
