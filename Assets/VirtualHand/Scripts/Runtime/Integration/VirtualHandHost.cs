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
        readonly HashSet<(SeatedHandSide side, long tsBits, long epoch, ulong seq)> _grantedFrames
            = new HashSet<(SeatedHandSide, long, long, ulong)>();

        // r15 (hb-20261202-2219): the CURRENT authorized source per hand.
        // A ticket is only valid when it was presented by the source now
        // registered for that hand — the auto-drill's synthetic Submit
        // point binds to the live producer, and a stale/unregistered one
        // can never grant.
        readonly ITrackedJointSource[] _authorizedSources =
            new ITrackedJointSource[2];

        /// <summary>
        /// r15: registers the CURRENT authorized joint source for one hand
        /// (called by KeyboardHostAuthorityLink.BindSource). Passing null
        // disowns the hand (tracking loss/session close).
        /// </summary>
        public void RegisterAuthoritySource(SeatedHandSide side,
            ITrackedJointSource source)
        {
            _authorizedSources[side == SeatedHandSide.Left ? 0 : 1] = source;
        }

        /// <summary>r15: the source currently authorized for a hand (or null).</summary>
        public ITrackedJointSource AuthorizedSource(SeatedHandSide side)
        {
            return _authorizedSources[side == SeatedHandSide.Left ? 0 : 1];
        }

        /// <summary>r13: bounded ticket ledger (FIFO eviction).</summary>
        public const int MaxTickets = 4096;
        private readonly Queue<(SeatedHandSide, long, long, ulong)> _ticketOrder = new Queue<(SeatedHandSide, long, long, ulong)>();

        /// <summary>
        /// r13 (hb-20261202-1914): grants one-frame authority for the given
        /// side at the given frame identity (timestamp + producer epoch +
        /// sequence). True exactly once per (side, timestamp, epoch,
        /// sequence); requires the host to be enabled AND a NAMED producer
        /// epoch with a positive frame sequence. The ticket set is
        /// BOUNDED — entries evict FIFO, so it cannot grow unbounded.
        /// </summary>
        public bool TakeFrameAuthority(SeatedHandSide side, double frameTimestamp,
            long producerEpoch, ulong frameSequence,
            ITrackedJointSource presentingSource = null)
        {
            if (!_enabled) return false;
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

            long tsBits = System.BitConverter.DoubleToInt64Bits(frameTimestamp);
            var identity = (side, tsBits, producerEpoch, frameSequence);

            bool added = _grantedFrames.Add(identity);
            if (added)
            {
                _ticketOrder.Enqueue(identity);
                while (_ticketOrder.Count > MaxTickets)
                    _grantedFrames.Remove(_ticketOrder.Dequeue()); // FIFO eviction: bounded
            }
            return added; // false when already consumed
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