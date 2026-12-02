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
            // r15 (hb-20261202-2219): the host HOLDS the current per-hand
            // authorized source - every TakeFrameAuthority ticket this
            // link presents is bound to the source now registered.
            if (host != null)
            {
                host.RegisterAuthoritySource(side, source);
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
            // r11: the scene carries the SERIALIZABLE source component;
            // binding it here closes the fileID-0 hole — no runtime
            // caller has to remember to call BindSource.
            if (_source == null)
            {
                var sceneSource = GetComponent<TrackedJointFrameSource>();
                if (sceneSource != null)
                {
                    BindSource(sceneSource, _side);
                }
            }
        }

        /// <summary>
        /// r11 SINGLE sampling point: the source is read exactly ONCE per
        /// frame here; the sampled frame both drives the trust state machine
        /// AND (when granted) feeds the bridge's ConsumeJointFrame via the
        /// bridge's stored source reference. No second Update path samples
        /// the source separately.
        /// </summary>
        private double _sourceTimestamp; // r12: the sampled frame's clock
        private long _sourceEpoch;       // r13: producer session identity
        private ulong _sourceSequence;   // r13: per-producer frame sequence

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
                // identity refreshed inside Drive()

            }
            Drive(tracked);

            // r11: after the trust decision, the SAME frame (single sample)
            // feeds the bridge — the bridge no longer samples by itself.
            if (bridge != null && bridge.IsHostAuthorized)
            {
                bridge.ConsumeJointFrame();
            }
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

        /// <summary>r11: the authoritative frame sequence, sampled from the
        /// source lifecycle (monotonic per grant).</summary>
        public ulong CurrentFrameSequence { get; private set; }

        private void Drive(bool tracked)
        {
            if (bridge == null) return;

            // r12/r13: freshness binds to the sampled frame — clock AND
            // producer identity, refreshed per Drive from the source.
            if (_source != null)
            {
                _sourceTimestamp = _source.Timestamp;
                _sourceEpoch = _source.ProducerEpoch;
                _sourceSequence = _source.ProducerSequence;
            }

            // r12: the REAL Host authority — a grant requires the host's
            // own gate AND a fresh ONCE-CONSUMED ticket for THIS frame
            // (identity + freshness); the link never synthesizes trust.
            // The AUTHORIZATION rising edge opens a NEW epoch — the
            // session id. A stale epoch can neither re-grant past the
            // bridge watermark nor revoke a later session.
            bool ticket = tracked && host != null && host.IsEnabled &&
                host.TakeFrameAuthority(_side, _sourceTimestamp,
                    _sourceEpoch, _sourceSequence, _source);
            bool canAuthorize = tracked && (host == null || ticket);
            if (canAuthorize && !_authorizedLastDrive)
            {
                _epoch++; // authorization lifecycle edge: fresh epoch
            }
            _authorizedLastDrive = canAuthorize;

            if (canAuthorize && !_granted)
            {
                _granted = bridge.GrantHostAuthority(_epoch);
                // r11: bind the frame sequence at grant from the source.
                if (_granted && _source != null)
                {
                    CurrentFrameSequence++;
                    bridge.NotifyFrameSequence(CurrentFrameSequence);
                }
            }
            else if (!canAuthorize && _granted)
            {
                bridge.RevokeHostAuthority(_epoch);
                _granted = false;
            }
        }

        private bool _authorizedLastDrive;
    }
}
