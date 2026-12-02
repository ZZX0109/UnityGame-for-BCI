using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 7): the SCENE's authorized-contact consumer.
    ///
    /// This component subscribes to the Host interaction route: it polls the
    /// <see cref="HandInteractionRouter"/> edge events (GraspStart/GraspEnd,
    /// which the router emits only while <c>InputTrusted</c> is true — the
    /// Host's trust gate) and translates the tracked hand root's board-local
    /// fingertip position into a positioned contact probe for the
    /// <see cref="KeyboardContactIngress"/>. Character text therefore reaches
    /// the buffer ONLY through the existing Host-authorized event path:
    /// tracked pose → trusted router edges → canonical seam classification →
    /// episode-identified ingress. No scripted probe, no direct injection.
    ///
    /// No live XR/device input is claimed: when no tracked hand rig is
    /// present the bridge stays idle and the ingress counters stay at zero.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Keyboard Contact Bridge")]
    [DisallowMultipleComponent]
    public sealed class KeyboardContactBridge : MonoBehaviour
    {
        [Tooltip("Host interaction router providing trusted gesture edges.")]
        public HandInteractionRouter router;

        [Tooltip("Authorized-contact ingress consuming the positioned probes.")]
        public KeyboardContactIngress ingress;

        [Tooltip("Tracked hand root (rig palm) whose board-local position is probed; null = idle.")]
        public Transform trackedHandRoot;

        [Tooltip("Contact threshold: board-local distance to a key center that counts as a press (metres).")]
        public float pressRadiusMeters = 0.008f;

        private long _episodeId;
        private FingerContactState _left, _right;
        private int _trustedRefusals;
        private int _offBoardProbes;

        private struct FingerContactState
        {
            public bool Down;
            public long Episode;
            public KeyboardLab.Finger Finger;
        }

        /// <summary>Probes refused because the router input was not trusted (typed diagnostics).</summary>
        public int TrustedRefusals { get { return _trustedRefusals; } }

        /// <summary>Probes refused because the hand was off the board (typed diagnostics).</summary>
        public int OffBoardProbes { get { return _offBoardProbes; } }

        private void Awake()
        {
            if (router == null)
                router = GetComponent<HandInteractionRouter>();
            if (ingress == null)
                ingress = GetComponent<KeyboardContactIngress>();
        }

        /// <summary>
        /// Consumes the router's current edge events once per frame. A
        /// GraspStart edge (only emitted when the router input is trusted)
        /// opens an episode and probes the board; the matching GraspEnd
        /// closes it. Untrusted frames produce no edges at all by the
        /// router's own contract — the bridge additionally guards with
        /// InputTrusted so a stale edge can never probe.
        /// </summary>
        public void Tick()
        {
            if (router == null || ingress == null) return;

            ConsumeSide(SeatedHandSide.Left, router.LeftEvent, router.LeftHeld, router.InputTrusted);
            ConsumeSide(SeatedHandSide.Right, router.RightEvent, router.RightHeld, router.InputTrusted);
        }

        private void ConsumeSide(SeatedHandSide side, HandGestureEvent edge, bool held, bool trusted)
        {
            if (edge.type == HandGestureType.None) return;

            var state = side == SeatedHandSide.Left ? ref _left : ref _right;

            if (edge.type == HandGestureType.GraspStart)
            {
                if (!trusted)
                {
                    _trustedRefusals++;
                    return;
                }
                if (state.Down) return; // episode already open

                var probe = BoardLocalOf(side);
                var finger = side == SeatedHandSide.Left
                    ? KeyboardLab.Finger.LeftIndex
                    : KeyboardLab.Finger.RightIndex;

                if (!Diagnostics.VirtualKeyboardGeometry.TryGetCandidate(
                        probe.x, probe.y, probe.z, out var candidate))
                {
                    _offBoardProbes++;
                    return;
                }
                state.Down = true;
                state.Episode = ++_episodeId;
                state.Finger = finger;
                ingress.HandleContactDown(state.Episode, finger, candidate.Key, probe);
            }
            else if (edge.type == HandGestureType.GraspEnd && state.Down)
            {
                state.Down = false;
                ingress.HandleContactUp(state.Episode, state.Finger);
            }
        }

        /// <summary>
        /// Board-local fingertip position of the tracked hand root. With no
        /// rig attached the bridge reports an off-board point (typed refusal
        /// upstream), never a fabricated key position.
        /// </summary>
        private Vector3 BoardLocalOf(SeatedHandSide side)
        {
            if (trackedHandRoot == null)
            {
                _offBoardProbes++;
                return new Vector3(0f, 0f, -1f); // strictly off the board slab
            }
            var local = transform.InverseTransformPoint(trackedHandRoot.position);
            return new Vector3(local.x, local.y, 0f);
        }

        private void Update()
        {
            Tick();
        }
    }
}
