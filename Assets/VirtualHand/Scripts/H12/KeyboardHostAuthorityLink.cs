using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 10): the scene's PRODUCTION composition root for
    /// keyboard contact authorization. Binds the bridge's non-serialized
    /// <see cref="ITrackedJointSource"/> (an interface — the scene Inspector
    /// cannot serialize it) and drives the epoch-gated Host trust gate from
    /// the source's real tracking lifecycle: grant when the source produces
    /// a valid tracked frame, revoke by epoch on loss. Recovery opens a NEW
    /// epoch, so a stale session id can neither revoke nor re-grant. Nothing
    /// anywhere can self-authorize by setting a bool.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Keyboard Host Authority Link")]
    [DisallowMultipleComponent]
    public sealed class KeyboardHostAuthorityLink : MonoBehaviour
    {
        [Tooltip("Bridge whose trust gate this link owns (auto-found when null).")]
        public KeyboardContactBridge bridge;

        [Tooltip("Ingress consuming the bridge's typed probes (auto-found when null).")]
        public KeyboardContactIngress ingress;

        [Tooltip("Optional Host whose IsEnabled gates probing (auto-found when null).")]
        public VirtualHandHost host;

        private ITrackedJointSource _source;
        private SeatedHandSide _side = SeatedHandSide.Left;
        private long _epoch;
        private bool _granted;

        /// <summary>The live epoch (0 = no session yet).</summary>
        public long CurrentEpoch { get { return _epoch; } }

        /// <summary>Whether this link currently holds granted trust.</summary>
        public bool IsGranted { get { return _granted; } }

        /// <summary>
        /// Production binding: injects the non-serializable joint source
        /// into the bridge and (re)opens the authorization lifecycle.
        /// </summary>
        public void BindSource(ITrackedJointSource source, SeatedHandSide side)
        {
            // EditMode test components never run Awake — resolve self-wiring
            // here too (idempotent with the Awake path).
            if (bridge == null) bridge = GetComponent<KeyboardContactBridge>();
            _source = source;
            _side = side;
            if (bridge != null)
            {
                bridge.jointSource = source;
                bridge.side = side;
            }
        }

        private void Awake()
        {
            if (bridge == null) bridge = GetComponent<KeyboardContactBridge>();
            if (ingress == null) ingress = GetComponent<KeyboardContactIngress>();
            if (bridge != null && bridge.ingress == null && ingress != null)
            {
                bridge.ingress = ingress;
            }
        }

        /// <summary>
        /// r10 runtime caller: samples the source each frame; a valid frame
        /// grants (or keeps) trust for the current epoch, an invalid/absent
        /// frame revokes BY EPOCH.
        /// </summary>
        private void Update()
        {
            TrackedJointSample[] samples;
            bool tracked = false;
            if (_source != null && _source.TryGetJoints(_side, out samples)
                && samples != null && samples.Length > 0)
            {
                // r10: a source "running" with EVERY joint invalid is a
                // tracking-LOSS frame, not tracking — authority requires at
                // least one valid joint sample.
                for (int i = 0; i < samples.Length; i++)
                {
                    if (samples[i].IsValid)
                    {
                        tracked = true;
                        break;
                    }
                }
            }
            Drive(tracked);
        }

        /// <summary>
        /// r10 test seam: drives the same grant/revoke state machine with a
        /// fixed tracked answer (EditMode cannot flow Time/Update). The
        /// production Update path never calls this.
        /// </summary>
        public void DriveForTest(bool tracked)
        {
            Drive(tracked);
        }

        private void Drive(bool tracked)
        {
            if (bridge == null) return;
            if (host != null && !host.IsEnabled)
            {
                tracked = false; // Host gate closed: no probing authority
            }

            if (tracked && !_granted)
            {
                _epoch++; // fresh session: strictly newer epoch
                _granted = bridge.GrantHostAuthority(_epoch);
            }
            else if (!tracked && _granted)
            {
                bridge.RevokeHostAuthority(_epoch);
                _granted = false;
            }
        }
    }
}
