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
            set
            {
                // r11 (hb-20261203 review): a REAL provider replacement is a
                // production lifecycle transition — the new provider's
                // timestamp domain is unknown, so the freshness anchors
                // re-arm here (not auto-admitting arbitrary regressions:
                // only an actual identity change resets).
                if (!ReferenceEquals(contactPoseProvider, value))
                {
                    contactPoseProvider = value;
                    ResetContactFeedsForSegment();
                }
            }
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

        /// <summary>r13 (hb-20261203 kimi review): per-side ledger of
        /// already-consumed switch frames, keyed to (source identity,
        /// timestamp) - the consume-once guarantee for sticky cached
        /// frames, WITHOUT colliding a DIFFERENT source that legitimately
        /// reuses the same timestamp, and bounded by clearing on source
        /// identity change.</summary>
        readonly System.Collections.Generic.HashSet<(string source, double ts)>[] _consumedSwitchTimes =
            new System.Collections.Generic.HashSet<(string, double)>[]
            { new System.Collections.Generic.HashSet<(string, double)>(),
              new System.Collections.Generic.HashSet<(string, double)>() };

        /// <summary>r13: the source identity each side's ledger is currently
        /// scoped to; an identity change clears that side's ledger.</summary>
        readonly string[] _ledgerSourceIdentity = new string[2];

        /// <summary>
        /// r10 (hb-20261203 review): the ONLY provenance label eligible for
        /// measured device contact. The provenance lattice is preserved:
        /// "replay"/"manual"/"mirror"/"inferred" frames are never laundered
        /// into measured contact eligibility, and an UNDECLARED label is
        /// refused just as hard (fail closed).
        /// </summary>
        internal const string ContactProvenance = "device";

        /// <summary>
        /// r10: pulls the latest authorized frames from the bound provider
        /// into the shared buffer so the contact consumers' TickFromHost
        /// consumes REAL host-fed frames. Integrity gates, in order: the
        /// frame must be a MEASURED DEVICE frame (declared inputSource,
        /// not mirrored), carry a finite timestamp, then samples are BUILT
        /// AND VALIDATED FIRST (r11: positions AND rotations finite; at
        /// least one finite VALID sample required) and only then do the
        /// per-side freshness gate, sequence counter and anchors commit.
        /// A poison frame (one valid=true joint with a NaN position) can
        /// no longer push as measured or advance the anchor.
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

                // r10 provenance lattice: ONLY measured device frames are
                // eligible for contact production. Mirrored (display-only),
                // replayed, manual and inferred frames are refused here so
                // they can never enter the contact pipeline as "device".
                if (frame.isMirrored)
                    continue;
                if (!string.Equals(frame.inputSource, ContactProvenance,
                        System.StringComparison.Ordinal))
                    continue;

                // r10: a non-finite timestamp defeats every monotonic
                // comparison — refused before it can poison the anchor.
                if (double.IsNaN(frame.timestamp) || double.IsInfinity(frame.timestamp))
                    continue;

                // r11 (hb-20261203 review): BUILD AND VALIDATE FIRST —
                // validity flags, positions AND rotations are all finite-
                // checked here; only a sample with a fully finite pose can
                // stay valid. The commit gate below runs AFTER this pass.
                var samples =
                    new Neuralife.VirtualHand.Tracking.TrackedJointSample[
                        Neuralife.VirtualHand.Tracking.TrackedJointSourceSeam.JointCount];
                int finiteValid = 0;
                // r12: bound by BOTH arrays - a shorter validity array can
                // never be over-indexed.
                int n = System.Math.Min(samples.Length, frame.jointPoses.Length);
                n = System.Math.Min(n, frame.jointValidity.Length);
                for (int j = 0; j < n; j++)
                {
                    bool valid = frame.jointValidity[j];
                    if (valid)
                    {
                        var pose = frame.jointPoses[j];
                        if (!IsFinite(pose.position) || !IsFinite(pose.rotation))
                            valid = false; // a non-finite pose is NEVER a valid sample
                    }
                    if (valid) finiteValid++;
                    samples[j] = new Neuralife.VirtualHand.Tracking.TrackedJointSample
                    {
                        JointId = j + 1, // official ids are 1..26, array is 0..25
                        Pose = frame.jointPoses[j],
                        IsValid = valid,
                    };
                }

                // r11: the commit gate — a frame with ZERO finite valid
                // samples (e.g. the one-NaN-valid-joint poison case) does
                // NOT push, does NOT advance the sequence, and does NOT
                // move the freshness anchor.
                if (finiteValid == 0)
                    continue;

                // r12 (hb-20261203 review): the switch signal is EDGE-
                // TRIGGERED and CONSUMED ONCE. The provider stamps the
                // reason on the one authorized frame after an identity
                // transition; the host records that frame's timestamp in a
                // per-side consumed ledger. The FIRST sight of a switch
                // frame re-arms this side's anchor (its new timestamp
                // domain starts); later ticks with the SAME cached sticky
                // frame find the timestamp already consumed and fall
                // through to the normal freshness gate, which refuses the
                // identical timestamp - no double push, no sequence
                // inflation, and the switch frame itself is never eaten
                // by the OLD segment's anchor.
                bool switchArmed = !string.IsNullOrEmpty(frame.sourceSwitchReason);
                if (switchArmed)
                {
                    // r13: scope the ledger to the CURRENT source identity;
                    // an identity change clears stale entries.
                    string identity = contactPoseProvider.name + "|" + frame.inputSource;
                    if (_ledgerSourceIdentity[sideIdx] != identity)
                    {
                        _ledgerSourceIdentity[sideIdx] = identity;
                        _consumedSwitchTimes[sideIdx].Clear();
                    }
                    var key = (identity, frame.timestamp);
                    if (_consumedSwitchTimes[sideIdx].Contains(key))
                        switchArmed = false; // same sticky frame: already consumed
                    else
                        _consumedSwitchTimes[sideIdx].Add(key);
                }

                if (switchArmed)
                {
                    // The declared switch re-arms this side's anchor: the
                    // new segment's timestamp domain starts over.
                    _lastPushedFrameTime[sideIdx] = null;
                    _lastPushedSequence[sideIdx] = 0;
                }
                else if (_lastPushedFrameTime[sideIdx].HasValue
                    && frame.timestamp <= _lastPushedFrameTime[sideIdx].Value)
                {
                    // Freshness: a side is pushed only on NEWER data.
                    continue;
                }

                _contactFrameSequence++; // monotonic across ALL sides
                _lastPushedSequence[sideIdx] = _contactFrameSequence;
                _lastPushedFrameTime[sideIdx] = frame.timestamp;

                buffer.Push(side, samples, frame.timestamp, ContactProvenance,
                    _contactFrameSequence, measured: true);
            }
        }

        /// <summary>r11: finite check for a Vector3.</summary>
        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);

        /// <summary>r11: finite check for a Quaternion (rotation is part of
        /// the consumed pose contract, so its components are validated too).</summary>
        static bool IsFinite(Quaternion q) =>
            !float.IsNaN(q.x) && !float.IsNaN(q.y) && !float.IsNaN(q.z) && !float.IsNaN(q.w)
            && !float.IsInfinity(q.x) && !float.IsInfinity(q.y)
            && !float.IsInfinity(q.z) && !float.IsInfinity(q.w);

        /// <summary>
        /// r10 (hb-20261203 review): a source/segment RESET (provider restart,
        /// session reopen) re-arms the per-side freshness anchors so the new
        /// segment's timestamps — whatever domain they restart from — are
        /// admitted. Without this, a reset provider could be permanently
        /// locked out by the old segment's ceiling.
        /// </summary>
        internal void ResetContactFeedsForSegment()
        {
            _lastPushedFrameTime[0] = _lastPushedFrameTime[1] = null;
            _lastPushedSequence[0] = _lastPushedSequence[1] = 0;
            _consumedSwitchTimes[0].Clear();
            _consumedSwitchTimes[1].Clear();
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