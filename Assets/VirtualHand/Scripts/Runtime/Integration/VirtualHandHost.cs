using UnityEngine;
using Neuralife.VirtualHand.Tracking;
using System.Collections.Generic;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// The single entry point that a host game uses to embed the Neuralife
    /// Virtual Hand System.  It owns the FirstPersonHands prefab instance,
    /// routes input, manages appearance, and multiplexes gesture events to
    /// the game's <see cref="IGameHandActionAdapter"/>.
    /// 
    /// Usage from a host:
    ///   1. Instantiate FirstPersonHands.prefab under the tracking origin.
    ///   2. Add a VirtualHandHost component to that root.
    ///   3. Assign the adapter in the Inspector.
    ///   4. The hands appear and follow the configured input providers.
    ///   5. Call SetEnabled(false) to hide hands and restore game input.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Virtual Hand Host")]
    [DisallowMultipleComponent]
    public sealed class VirtualHandHost : MonoBehaviour
    {
        [Header("Input routing")]
        public HandInputRouter inputRouter;

        [Tooltip("Produces the grasp edges handed to the adapter. Auto-found on this object.")]
        public HandInteractionRouter interactionRouter;

        [Tooltip("Independent setting for the teaching hand overlay. Controls the guidance " +
                 "hand only — never the player's own hands.")]
        public bool guidanceOverlayEnabled = true;

        [Tooltip("Optional guidance hand shown by GuidanceStart / hidden by GuidanceEnd.")]
        public GuidanceHandController guidance;

        /// <summary>
        /// The separate Guidance Overlay setting required by spec 6.3. Toggling it starts
        /// or stops the teaching hand and nothing else: it deliberately does not touch the
        /// player's drivers, the input source, or the appearance of the tracked hands.
        /// </summary>
        public bool GuidanceOverlay
        {
            get => guidanceOverlayEnabled;
            set
            {
                if (guidanceOverlayEnabled == value)
                    return;
                guidanceOverlayEnabled = value;
                if (!value && guidance)
                    guidance.Hide();
            }
        }

        [Header("Appearance")]
        public HandAppearanceController appearance;

        [Header("Game integration")]
        [Tooltip("The owning game's adapter; null when standalone/demo mode.")]
        public IGameHandActionAdapter adapter;

        /// <summary>Disable to hide hands and suspend all hand input processing.</summary>
        public bool IsEnabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                ApplyEnabled();
            }
        }
        bool _enabled = true;

        // r12 (GLM-H12-101): once-consumed per-frame AUTHORITY tickets.
        // A consumer (e.g. KeyboardHostAuthorityLink) must present the
        // frame timestamp each frame; the same (side, timestamp) is
        // granted EXACTLY ONCE, so a stale or replayed frame can never
        // re-arm authority. This is the real Host gate — components
        // cannot self-authorize by setting a bool.
        // r14 (hb-20261202-2020): LOSSLESS once-consumed identity — the
        // exact (side, timestamp-bits, epoch, sequence) tuple is the
        // ticket key. The r13 layout compressed epoch/seq to 16 bits and
        // XOR-mixed them into the timestamp, so two distinct producers
        // could collide into one slot; a tuple cannot.
        // r16 (hb-20261202-2219): the FIFO ticket ledger is RETIRED — the
        // per-side monotonic (epoch, sequence) watermark below provides
        // the same bounded-memory replay safety WITHOUT an eviction
        // window: an old tuple can never re-qualify.

        // r15 (hb-20261202-2219): the CURRENT authorized source per hand.
        // A ticket is only valid when it was presented by the source now
        // registered for that hand — the auto-drill's synthetic Submit
        // point binds to the live producer, and a stale/unregistered one
        // can never grant.
        readonly ITrackedJointSource[] _authorizedSources =
            new ITrackedJointSource[2];

        /// <summary>
        /// r17 (hb-20261203 review): the watermark is keyed to the SOURCE
        /// GENERATION — every register/disown bumps the generation for the
        /// hand, so a REAL replacement source (or a re-registered one)
        /// starts with a disarmed watermark instead of inheriting the old
        /// source's (epoch, seq) ceiling.
        /// </summary>
        readonly int[] _sourceGeneration = new int[2];

        /// <summary>
        /// r18 (hb-20261203 review): the generation each side's watermark
        /// was LAST WRITTEN under. TakeFrameAuthority reads it and treats
        /// the watermark as disarmed whenever it does not match the
        /// current <see cref="_sourceGeneration"/> — the generation key is
        /// enforced on the grant path, not merely recorded.
        /// </summary>
        readonly int[] _watermarkGeneration = new int[2];

        /// <summary>r18: the current source generation for a side (read-only
        /// observation for diagnostics and tests).</summary>
        public int SourceGeneration(SeatedHandSide side)
        {
            int idx = SideIndex(side);
            return idx < 0 ? 0 : _sourceGeneration[idx];
        }

        /// <summary>
        /// r17: the last granted frame timestamp per side (finite-checked).
        /// A newer tuple whose timestamp REGRESSES below it is refused —
        /// sequence/epoch advance alone cannot launder a rewound clock.
        /// Reset on source re-registration.
        /// </summary>
        readonly double?[] _lastGrantedTime = new double?[2];

        /// <summary>
        /// r15: registers the CURRENT authorized joint source for one hand
        /// (called by KeyboardHostAuthorityLink.BindSource). Passing null
        // disowns the hand (tracking loss/session close).
        /// r17: registration of a DIFFERENT source (or a disown) BUMPS the
        /// source generation and disarms the per-side watermark + granted-
        /// time anchor — a real replacement source starting its own
        /// (epoch=1, seq=1) must be admitted.
        /// r18 (hb-20261203 review): SAME-source re-registration is
        /// IDEMPOTENT — the anchors are preserved, so a re-presented old
        /// tuple cannot launder through a re-register that changed nothing.
        /// The generation is keyed to real lifecycle events only.
        /// </summary>
        public void RegisterAuthoritySource(SeatedHandSide side,
            ITrackedJointSource source)
        {
            int idx = SideIndex(side);
            if (idx < 0) return; // Unspecified/unknown: nothing to bind

            // r18: lifecycle semantics — only a DISOWN (null) or an actual
            // source IDENTITY REPLACEMENT resets the stream; re-registering
            // the currently registered source is a no-op for the anchors.
            if (!ReferenceEquals(_authorizedSources[idx], source))
            {
                _authorizedSources[idx] = source;
                _sourceGeneration[idx]++;
                _watermark[idx] = (0, 0);        // disarmed: fresh identity
                _watermarkGeneration[idx] = _sourceGeneration[idx];
                _lastGrantedTime[idx] = null;    // fresh time anchor
            }
        }

        /// <summary>r15: the source currently authorized for a hand (or null).</summary>
        public ITrackedJointSource AuthorizedSource(SeatedHandSide side)
        {
            int idx = SideIndex(side);
            return idx < 0 ? null : _authorizedSources[idx];
        }

        /// <summary>
        /// r17: strict side mapping — Unspecified/unknown values are
        /// INVALID (previously they silently aliased Right).
        /// </summary>
        static int SideIndex(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left) return 0;
            if (side == SeatedHandSide.Right) return 1;
            return -1;
        }

        /// <summary>r13: bounded ticket ledger (r16: monotonic watermarks).</summary>
        public const int MaxTickets = 4096;

        /// <summary>
        /// r16 (hb-20261202-2219): per-side MONOTONIC (epoch, sequence)
        /// watermark. A ticket grants only when it advances the watermark;
        /// ANY re-presented or older tuple is refused forever — evicted or
        /// not, replaying an old frame can never re-qualify. The watermark
        /// is reset (disarmed) when a NEW epoch appears, so a producer
        /// restart re-arms from 1 legitimately while same-epoch replays
        /// stay refused. Memory stays bounded: one (epoch, seq) pair per
        /// side, no per-ticket storage at all.
        /// </summary>
        private readonly (long epoch, ulong seq)[] _watermark =
            new (long, ulong)[2]; // index 0=left, 1=right; epoch 0 = disarmed

        /// <summary>
        /// r13 (hb-20261202-1914): grants one-frame authority for the given
        /// side at the given frame identity (timestamp + producer epoch +
        /// sequence). True exactly once per identity for the lifetime of
        /// the epoch: r16 replaces the r13 bounded-FIFO ticket ledger with
        /// a bounded monotonic per-side (epoch, sequence) watermark — an
        /// evicted/replayed old tuple NEVER re-qualifies. Requires the
        /// host to be enabled AND a NAMED producer epoch with a positive
        /// frame sequence.
        /// </summary>
        public bool TakeFrameAuthority(SeatedHandSide side, double frameTimestamp,
            long producerEpoch, ulong frameSequence,
            ITrackedJointSource presentingSource = null)
        {
            if (!_enabled) return false;
            int idx = SideIndex(side);
            if (idx < 0) return false; // Unspecified/unknown side grants nothing
            // r15 (hb-20261202-2219): a ticket is only valid when presented
            // by the CURRENT registered authorized source for that hand —
            // a stale/detached producer can never grant through old handles.
            var current = AuthorizedSource(side);
            if (current == null || presentingSource == null
                || !ReferenceEquals(current, presentingSource))
                return false;
            if (double.IsNaN(frameTimestamp) || double.IsInfinity(frameTimestamp)) return false;
            if (producerEpoch <= 0) return false;   // an unnamed producer epoch grants nothing
            if (frameSequence == 0) return false;   // unstamped frames grant nothing

            // r17 (hb-20261203 review): a NEWER tuple whose timestamp
            // REGRESSES below the last granted one launders a rewound
            // clock through the (epoch, seq) watermark — refused.
            double? lastTime = _lastGrantedTime[idx];
            if (lastTime.HasValue && frameTimestamp < lastTime.Value)
                return false;

            var (wmEpoch, wmSeq) = _watermark[idx];

            // r18 (hb-20261203 review): the generation key is ENFORCED —
            // a watermark written under an older source generation does
            // not qualify for the current source, whatever it holds.
            if (_watermarkGeneration[idx] != _sourceGeneration[idx])
            {
                wmEpoch = 0;
                wmSeq = 0;
            }

            if (producerEpoch > wmEpoch)
            {
                // A genuinely NEW producer epoch re-arms the watermark
                // (segment restart), but sequence 1 must still be the
                // entry point — a new epoch starting at an arbitrary high
                // sequence is accepted as-is (the epoch anchor moved).
                _watermark[idx] = (producerEpoch, frameSequence);
                _watermarkGeneration[idx] = _sourceGeneration[idx];
                _lastGrantedTime[idx] = frameTimestamp;
                return true;
            }
            if (producerEpoch < wmEpoch)
                return false; // an older epoch is a replay of retired producer state

            // Same epoch: strictly monotonic sequence — replay or regression
            // (including ANY previously granted ticket) is refused forever.
            if (frameSequence <= wmSeq)
                return false;
            _watermark[idx] = (wmEpoch, frameSequence);
            _watermarkGeneration[idx] = _sourceGeneration[idx];
            _lastGrantedTime[idx] = frameTimestamp;
            return true;
        }

        public HandAppearanceMode AppearanceMode
        {
            get => appearance ? appearance.Mode : HandAppearanceMode.Realistic;
            set { if (appearance) appearance.Mode = value; }
        }

        HandTrackingFrame _leftFrame, _rightFrame;
        HandGestureEvent _leftGesture, _rightGesture;
        HandRigDriver _leftHand, _rightHand;

        void Awake()
        {
            if (!inputRouter)
                inputRouter = GetComponent<HandInputRouter>();
            if (!appearance)
                appearance = GetComponent<HandAppearanceController>();
            if (!interactionRouter)
                interactionRouter = GetComponent<HandInteractionRouter>();
            if (!guidance)
                guidance = GetComponent<GuidanceHandController>();

            var drivers = GetComponentsInChildren<HandRigDriver>(true);
            foreach (var d in drivers)
            {
                if (d.IsMirrored) _leftHand = d;
                else _rightHand = d;
            }

            ApplyEnabled();
        }

        void Update()
        {
            if (!_enabled)
                return;

            // The host is the single consumer of interaction events. Reading them from
            // the router here — rather than letting the router call the adapter itself —
            // is what guarantees the adapter sees each grasp edge exactly once even when
            // the hand is ticked from both Update and before-render.
            if (interactionRouter)
            {
                interactionRouter.Tick();
                _leftGesture = interactionRouter.LeftEvent;
                _rightGesture = interactionRouter.RightEvent;
            }

            if (adapter != null)
            {
                adapter.OnHandUpdate(_leftFrame, _rightFrame, _leftGesture, _rightGesture);
            }
        }

        void ApplyEnabled()
        {
            if (inputRouter)
                inputRouter.enabled = _enabled;
            if (_leftHand)
                _leftHand.gameObject.SetActive(_enabled);
            if (_rightHand)
                _rightHand.gameObject.SetActive(_enabled);
        }

        public HandRigDriver GetHand(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _leftHand : _rightHand;
    }
}