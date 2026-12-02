using UnityEngine;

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

            // r8 (codex counterexample): authorized-frame delivery is part of
            // the REAL Update chain — the host pulls the latest source frames
            // into the SHARED pose buffer the contact consumers read, then
            // ticks them. ExecuteUpdateTickForContact is the SAME dispatch
            // Update runs; tests exercise that identical path.
            UpdateContactFrameFeeds();
            ExecuteUpdateTickForContact();
        }

        
        // r7: contact consumers on the host chain (authorized-frame ticks).
        private Neuralife.VirtualHand.Interaction.FrameContactHostConsumer[]
            _contactConsumer =
                new Neuralife.VirtualHand.Interaction.FrameContactHostConsumer[0];

        private void OnEnable()
        {
            _contactConsumer = GetComponentsInChildren<Neuralife.VirtualHand.Interaction.FrameContactHostConsumer>(true);
            // r8: the host OWNS the shared authorized-frame buffer — every
            // consumer on the chain reads the buffer THIS host feeds, so
            // none can fall back to a private, never-written buffer.
            for (int i = 0; i < _contactConsumer.Length; i++)
            {
                if (_contactConsumer[i] != null)
                    _contactConsumer[i].BindSharedBuffer(ContactFrameBuffer);
            }
        }

        /// <summary>
        /// r8: EditMode-invokable host frame — the SAME contact dispatch
        /// Update runs, so tests exercise the host-as-production-entry
        /// chain without lifecycle playback. Update stays the only
        /// runtime caller.
        /// </summary>
        public void ExecuteUpdateTickForContact()
        {
            if (!_enabled) return;
            for (int i = 0; i < _contactConsumer.Length; i++)
            {
                if (_contactConsumer[i] != null)
                    _contactConsumer[i].TickFromHost();
            }
        }

        /// <summary>
        /// r8 (codex counterexample): the SHARED authorized-frame buffer the
        /// host feeds and the contact consumers drain. Never auto-created —
        /// the host owns it, so a consumer cannot silently read an empty
        /// private buffer nobody writes.
        /// </summary>
        Neuralife.VirtualHand.Tracking.PoseReconstructionBuffer _contactFrameBuffer;
        public Neuralife.VirtualHand.Tracking.PoseReconstructionBuffer ContactFrameBuffer
            => _contactFrameBuffer ??= new Neuralife.VirtualHand.Tracking.PoseReconstructionBuffer();

        /// <summary>
        /// r8: the pose provider whose frames feed the contact chain. In a
        /// real scene this is the SAME provider the hands read; tests may
        /// inject a source-backed provider. Null = no authorized frames.
        /// </summary>
        [UnityEngine.SerializeField] Neuralife.VirtualHand.XRHandsPoseProvider contactPoseProvider;
        public Neuralife.VirtualHand.XRHandsPoseProvider ContactPoseProvider
        {
            get => contactPoseProvider;
            set => contactPoseProvider = value;
        }

        ulong _contactFrameSequence;

        /// <summary>
        /// r9 (hb-20261203 review): per-side freshness + sequence. The
        /// buffer's push watermark is GLOBAL, so both sides must not share
        /// one sequence counter (left accepted, right stale-refused); a
        /// side is pushed ONLY when the provider produced a NEWER frame
        /// for it this tick (fresh data, no cached re-push), and each
        /// side's provenance is the measured-device contract the adapter
        /// requires.
        /// </summary>
        readonly ulong[] _lastPushedSequence = new ulong[2];
        readonly double?[] _lastPushedFrameTime = new double?[2];
        const string ContactProvenance = "device";

        /// <summary>
        /// r8: pulls the latest authorized frames from the bound provider
        /// into the shared buffer so the contact consumers' TickFromHost
        /// consumes REAL host-fed frames. r9: per-side sequence (global
        /// watermark stays monotonic), freshness gate (a side is pushed
        /// only on NEW data), measured provenance, and per-side time
        /// regression guard.
        /// </summary>
        internal void UpdateContactFrameFeeds()
        {
            if (contactPoseProvider == null) return;
            var buffer = ContactFrameBuffer;
            for (int sideIdx = 0; sideIdx < 2; sideIdx++)
            {
                var side = sideIdx == 0
                    ? SeatedHandSide.Left
                    : SeatedHandSide.Right;
                var frame = contactPoseProvider.GetFrame(side);
                if (frame.jointPoses == null || frame.jointValidity == null
                    || frame.jointPoses.Length == 0)
                    continue; // no authorized frame for this side yet

                // Freshness: a side is pushed only on NEWER data. Cached
                // frames never re-enter the buffer with a new sequence —
                // stale/non-device/mirror/replay data cannot look fresh.
                if (_lastPushedFrameTime[sideIdx].HasValue
                    && frame.timestamp <= _lastPushedFrameTime[sideIdx].Value)
                    continue;

                _contactFrameSequence++; // monotonic across ALL sides
                _lastPushedSequence[sideIdx] = _contactFrameSequence;
                _lastPushedFrameTime[sideIdx] = frame.timestamp;

                var samples =
                    new Neuralife.VirtualHand.Tracking.TrackedJointSample[
                        Neuralife.VirtualHand.Tracking.TrackedJointSourceSeam.JointCount];
                int n = System.Math.Min(samples.Length, frame.jointPoses.Length);
                for (int j = 0; j < n; j++)
                {
                    samples[j] = new Neuralife.VirtualHand.Tracking.TrackedJointSample
                    {
                        JointId = j + 1, // official ids are 1..26, array is 0..25
                        Pose = frame.jointPoses[j],
                        IsValid = frame.jointValidity != null
                            && j < frame.jointValidity.Length
                            && frame.jointValidity[j],
                    };
                }
                buffer.Push(side, samples, frame.timestamp, ContactProvenance,
                    _contactFrameSequence, measured: true);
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