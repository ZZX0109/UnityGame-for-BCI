using UnityEngine;
using Neuralife.VirtualHand.Tracking;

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

        // ------------------------------------------------------------------
        // GLM-H07-013 rework 6: injectable H03 frame ingress split into a
        // PENDING accepted sample and a separate held-display state.
        //
        //  - _pendingLeft/RightFrame: the one frame accepted since the last
        //    tick; consumed (cleared) by TickOnce, so a single accepted sample
        //    cannot refresh "measured" repeatedly across render ticks.
        //  - _lastLeft/RightTimestamp: the monotonic SOURCE-epoch waterline —
        //    advanced ONLY by finite, strictly newer timestamps; a null
        //    submission NEVER clears it (replays stay refused after a null),
        //    and non-finite timestamps are refused outright (no poisoning).
        //  - held display state: when no pending sample exists the tick still
        //    forwards the last accepted frame marked as a DISPLAY hold
        //    (measured=false via the jointless default), so downstream can
        //    display without re-labelling.
        // ------------------------------------------------------------------
        HandTrackingFrame? _pendingLeftFrame, _pendingRightFrame;
        double _lastLeftTimestamp, _lastRightTimestamp;
        bool _hasLeftTimestamp, _hasRightTimestamp;
        HandTrackingFrame _lastAcceptedLeft, _lastAcceptedRight;
        string _leftSourceEpoch = "", _rightSourceEpoch = "";
        bool _leftSawEmptySinceDeclare, _rightSawEmptySinceDeclare;
        bool _leftSuppressReason, _rightSuppressReason;
        string _leftOpenEpochReason = "", _rightOpenEpochReason = "";

        /// <summary>
        /// rework 6: held display state — the last ACCEPTED frame per side,
        /// retained after its pending consumption so downstream can display
        /// provenance without re-labelling it as fresh measurement.
        /// </summary>
        public HandTrackingFrame? LastAcceptedRight => _hasRightTimestamp
            ? (HandTrackingFrame?)_lastAcceptedRight : null;
        public HandTrackingFrame? LastAcceptedLeft => _hasLeftTimestamp
            ? (HandTrackingFrame?)_lastAcceptedLeft : null;

        /// <summary>
        /// Submit a fresh left-hand tracking frame (or null to clear
        /// freshness). dt for the filter is derived from the accepted
        /// timestamps; the monotonic source-epoch waterline survives null.
        /// </summary>
        public void SubmitLeftFrame(HandTrackingFrame? frame)
        {
            _pendingLeftFrame = AcceptFrame(frame, SeatedHandSide.Left, _pendingLeftFrame);
        }

        /// <summary>Submit a fresh right-hand tracking frame (or null to report loss).</summary>
        public void SubmitRightFrame(HandTrackingFrame? frame)
        {
            _pendingRightFrame = AcceptFrame(frame, SeatedHandSide.Right, _pendingRightFrame);
        }

        // rework 7: bounded overrun bookkeeping — an accepted frame that
        // replaces an UNCONSUMED pending means the previous sample is never
        // consumed; counted per side and logged in a bounded way (first +
        // every 32nd), never spammed per frame.
        int _leftPendingOverruns, _rightPendingOverruns;

        /// <summary>How many accepted frames overwrote an unconsumed pending for the side (diagnostic).</summary>
        public int GetPendingOverruns(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftPendingOverruns : _rightPendingOverruns;

        HandTrackingFrame? AcceptFrame(HandTrackingFrame? frame, SeatedHandSide side, HandTrackingFrame? existingPending)
        {
            bool isLeft = side == SeatedHandSide.Left;
            double lastTimestamp = isLeft ? _lastLeftTimestamp : _lastRightTimestamp;
            bool hasTimestamp = isLeft ? _hasLeftTimestamp : _hasRightTimestamp;

            if (frame == null)
            {
                // rework 7: a loss report NEVER clobbers a valid unconsumed
                // pending — the newest accepted sample survives until it is
                // consumed exactly once by the next tick; freshness then
                // clears on the following tick without a pending submission.
                // The waterline SURVIVES either way: a later replay of an
                // old timestamp stays refused.
                return existingPending;
            }

            var f = frame.Value;
            if (double.IsNaN(f.timestamp) || double.IsInfinity(f.timestamp))
                return existingPending;   // non-finite timestamps cannot poison the waterline — and must not erase a valid pending

            // rework 8/9/10: a DECLARED source switch opens a new source epoch
            // when the reason CHANGES from the remembered one; a frame with an
            // EMPTY reason clears the memory (the source stopped declaring),
            // so an A/B/A sequence — the SAME reason text declared again after
            // empty-reason frames in between — opens a fresh epoch each time.
            // At the epoch boundary the previous source's waterline does not
            // govern the new source's own clock, its unconsumed pending is
            // invalidated (the previous stream segment must never drive past
            // the switch), and dt restarts at zero. Within one epoch the
            // strictly-newer rule holds and dt derives normally.
            string reason = f.sourceSwitchReason ?? "";
            string remembered = isLeft ? _leftSourceEpoch : _rightSourceEpoch;
            bool sawEmpty = isLeft ? _leftSawEmptySinceDeclare : _rightSawEmptySinceDeclare;

            // rework 10: a new epoch starts when a non-empty reason is
            // declared AND (it differs from the remembered one OR at least one
            // empty-reason frame passed since the last declaration — the
            // A/B/A case). Empty-reason frames mark that flag and keep the
            // epoch's declaration alive (see below).
            bool newEpoch = !string.IsNullOrEmpty(reason)
                && (reason != remembered || sawEmpty);

            // rework 10: after the boundary notification the adapter's reason
            // memory is already EMPTY — a later same-text frame must be
            // stripped of its reason so the adapter sees a plain frame and
            // does not reset a second time; the strip holds until an
            // empty-reason frame ends the declared segment. A NEW-EPOCH frame
            // is never stripped: it carries the declaration that opens the
            // next segment and fires the boundary notification below.
            bool suppressing = isLeft ? _leftSuppressReason : _rightSuppressReason;
            bool emptyOriginal = string.IsNullOrEmpty(reason);
            if (suppressing && !newEpoch)
            {
                // strip already applied below; an EMPTY original reason marks
                // the saw-empty flag so the next same-text declaration is a
                // fresh A/B/A epoch
                if (emptyOriginal)
                {
                    if (isLeft) _leftSawEmptySinceDeclare = true;
                    else _rightSawEmptySinceDeclare = true;
                }
                f.sourceSwitchReason = "";
            }
            else if (emptyOriginal)
            {
                if (isLeft) { _leftSawEmptySinceDeclare = true; _leftSuppressReason = false; }
                else { _rightSawEmptySinceDeclare = true; _rightSuppressReason = false; }
                // the epoch's declaration stays alive on empty frames so the
                // adapter's filter reset fires on the epoch's first FILTERED
                // frame (the boundary frame itself is jointless)
                string open = isLeft ? _leftOpenEpochReason : _rightOpenEpochReason;
                if (!string.IsNullOrEmpty(open))
                    f.sourceSwitchReason = open;
            }
            else if (newEpoch)
            {
                if (isLeft)
                {
                    _leftSourceEpoch = reason;
                    _leftSawEmptySinceDeclare = false;
                    _leftOpenEpochReason = reason;
                }
                else
                {
                    _rightSourceEpoch = reason;
                    _rightSawEmptySinceDeclare = false;
                    _rightOpenEpochReason = reason;
                }
                // rework 10: the previous stream segment's unconsumed pending
                // is invalidated at the epoch boundary — it must never drive
                // past the declared switch — and the ADAPTER's filter is
                // reset NOW via direct notification: the boundary frame is
                // consumed jointless, so a same-text continuation could never
                // be distinguished from a new epoch by the adapter alone.
                // The reason is then stripped from later frames (until an
                // empty-reason frame ends the segment) so the adapter — whose
                // memory the notification cleared — never resets twice.
                if (adapter is GameIntegrationAdapter gameAdapter)
                    gameAdapter.NotifySourceEpochChange(side, reason);
                if (isLeft) { _pendingLeftFrame = null; _leftSuppressReason = true; }
                else { _pendingRightFrame = null; _rightSuppressReason = true; }
            }
            else
            {
                // same declaration, no empty frames in between: the epoch
                // declaration has reached the adapter on its first filtered
                // frame already — clear the open marker
                if (isLeft) _leftOpenEpochReason = ""; else _rightOpenEpochReason = "";
            }
            bool declaredSwitch = newEpoch;
            // rework 9: the reason must SURVIVE to the adapter's filter on the
            // epoch's first FILTERED frame — the boundary frame itself is
            // consumed jointless (no dt), so the reset would never fire if the
            // reason were stripped here. It is cleared only after the first
            // filtered frame of the epoch has carried it (adapter clears by
            // consuming: reset happens exactly once per epoch).
            if (hasTimestamp && !declaredSwitch && f.timestamp <= lastTimestamp)
                return existingPending;   // duplicate / out-of-order within one source epoch: refused

            // dt is derivable only within the same source epoch; the epoch
            // boundary (or the very first frame) restarts dt at zero
            f.lastDt = !declaredSwitch && hasTimestamp ? f.timestamp - lastTimestamp : 0.0;

            // accept: advance the waterline and remember the held-display frame
            if (isLeft) { _lastLeftTimestamp = f.timestamp; _hasLeftTimestamp = true; _lastAcceptedLeft = f; }
            else { _lastRightTimestamp = f.timestamp; _hasRightTimestamp = true; _lastAcceptedRight = f; }

            if (f.lastDt <= 0.0)
                return existingPending;   // epoch boundary / first frame: no dt yet, nothing fresh to consume

            // rework 10: the open-epoch declaration is consumed by the FIRST
            // FILTERED frame of the epoch — later empty frames are plain
            // empty again (so the adapter's own memory clears on them and an
            // A/B/A same-text switch resets once more)
            if (isLeft) _leftOpenEpochReason = ""; else _rightOpenEpochReason = "";

            // rework 7: this accepted frame replaces the pending — if a valid
            // one was still unconsumed, that is a bounded overrun worth counting
            if (existingPending.HasValue)
            {
                int overruns = isLeft ? ++_leftPendingOverruns : ++_rightPendingOverruns;
                if (overruns == 1 || overruns % 32 == 0)
                    Debug.Log($"[VirtualHandHost] {side} pending overrun #{overruns}: an accepted frame replaced an unconsumed one");
            }

            return f;
        }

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

        void Update() => TickOnce();

        /// <summary>
        /// One host tick, callable from EditMode tests (SendMessage on
        /// MonoBehaviour.Update is not allowed outside Play mode).
        /// </summary>
        public void TickOnce()
        {
            if (!_enabled)
                return;

            // GLM-H07-013 rework 7: the NON-TEST producer path. When a frame
            // source provider is wired (Inspector in a real scene), every
            // tick first pulls the H03 seam and submits fresh frames through
            // the SAME checked ingress the tests use — SubmitLeft/RightFrame
            // is called by production code, not only by test fixtures.
            PumpFromProvider();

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
                // rework 6: the pending accepted sample is consumed EXACTLY
                // once; without a new submission the tick forwards the
                // jointless default (zero fresh measured labels), so one
                // accepted sample cannot refresh "measured" repeatedly
                var leftForTick = _pendingLeftFrame ?? default;
                var rightForTick = _pendingRightFrame ?? default;
                bool hadLeft = _pendingLeftFrame.HasValue;
                bool hadRight = _pendingRightFrame.HasValue;
                _pendingLeftFrame = null;
                _pendingRightFrame = null;

                adapter.OnHandUpdate(leftForTick, rightForTick, _leftGesture, _rightGesture);
                if (!hadLeft) _leftFrame = default;    // held-display bookkeeping
                if (!hadRight) _rightFrame = default;

                // GLM-H07-013 rework 5: real output consumer — when the adapter
                // is the concrete GameIntegrationAdapter, its filtered poses
                // are converted to the 20-control contract and driven into the
                // per-hand rig, but ONLY for frames the pipeline labels
                // measured (loss never relabelled as measured).
                if (adapter is GameIntegrationAdapter gameAdapter)
                {
                    DriveMeasured(gameAdapter, SeatedHandSide.Left, ref _leftMeasuredControls, ref _leftHasMeasured);
                    DriveMeasured(gameAdapter, SeatedHandSide.Right, ref _rightMeasuredControls, ref _rightHasMeasured);
                }
            }
        }

        // ---- GLM-H07-013 rework 7: production frame pump over the H03 seam ----

        [Header("Frame source (H03 seam)")]
        [Tooltip("Optional production producer: when set, every tick first pulls this provider's H03 frames and submits them through the checked ingress.")]
        public XRHandsPoseProvider sourceProvider;

        // rework 8: per-side LAST-SUBMITTED watermark on the host pump. It
        // suppresses re-submitting the provider's held snapshot, and — unlike
        // the ingress waterline — it is per-SIDE and resets with the frame's
        // declared source epoch (sourceSwitchReason), so a new source with its
        // own lower timestamp clock opens a fresh episode instead of being
        // silently dropped by the previous source's high watermark.
        double _leftPumpedTimestamp = double.NegativeInfinity, _rightPumpedTimestamp = double.NegativeInfinity;
        string _leftPumpedEpoch = "", _rightPumpedEpoch = "";
        // rework 11: per-side pump epoch state mirroring the ingress contract
        // (AcceptFrame) — an empty-reason frame marks sawEmpty, and a frame
        // whose reason text REPEATS after that saw-empty gap is a NEW epoch
        // even though the text is unchanged (the A/B/A same-text case the
        // r11 review caught: the old text-equality check dropped such a
        // frame's lower timestamp before AcceptFrame could ever see it).
        bool _leftSawEmptySincePumpDeclare, _rightSawEmptySincePumpDeclare;

        void PumpFromProvider()
        {
            if (sourceProvider == null)
                return;

            sourceProvider.UpdateFromSource();
            PumpSide(SeatedHandSide.Left, ref _leftPumpedTimestamp, ref _leftPumpedEpoch, ref _leftSawEmptySincePumpDeclare);
            PumpSide(SeatedHandSide.Right, ref _rightPumpedTimestamp, ref _rightPumpedEpoch, ref _rightSawEmptySincePumpDeclare);
        }

        void PumpSide(SeatedHandSide side, ref double lastPumped, ref string lastEpoch, ref bool sawEmpty)
        {
            var f = sourceProvider.GetFrame(side);
            if (f.jointPoses == null)
                return;                    // the provider holds no frame yet — never fabricate one

            // rework 9: validate BEFORE stamping — a non-finite frame
            // timestamp is refused here and must never advance the pump
            // watermark (the ingress would refuse it too, but the pump's own
            // watermark would then suppress the next VALID frame)
            if (double.IsNaN(f.timestamp) || double.IsInfinity(f.timestamp))
            {
                Debug.Log($"[VirtualHandHost] {side} pump refused a non-finite frame (watermark unchanged)");
                return;
            }

            // rework 12 (r13): the duplicate check must compare against the
            // LAST UNTOUCHED identity, so capture it BEFORE any state update.
            // The r13 review caught the previous order: lastEpoch was
            // overwritten with the new reason first, so a frame
            // (same timestamp, NEW reason) after an ordinary frame compared
            // equal to itself and was dropped before AcceptFrame — the exact
            // opposite of "the pump hands frames over".
            string epoch = f.sourceSwitchReason ?? "";
            string previousEpoch = lastEpoch;
            double previousPumped = lastPumped;

            if (f.timestamp == previousPumped && string.Equals(epoch, previousEpoch, System.StringComparison.Ordinal))
            {
                // the EXACT held snapshot of the current declaration is
                // already submitted (the provider returns it verbatim between
                // source updates); any other frame — newer, older, or with a
                // different declaration — goes to the ingress, which owns the
                // epoch/waterline decisions
                return;
            }

            // state updates happen only after the duplicate check passed
            if (!string.IsNullOrEmpty(epoch))
            {
                if (epoch != previousEpoch) sawEmpty = false; // text changed: the gap state restarts
                lastEpoch = epoch;
            }
            else
            {
                sawEmpty = true;          // ordinary frame: the explicit end-of-segment marker
            }
            lastPumped = f.timestamp;

            if (side == SeatedHandSide.Left) SubmitLeftFrame(f);
            else SubmitRightFrame(f);
        }

        // ---- GLM-H07-013 rework 5: real output consumer ----

        float[] _leftMeasuredControls, _rightMeasuredControls;
        bool _leftHasMeasured, _rightHasMeasured;

        /// <summary>The 20-control array last driven into the side's rig from bridged filtered output (null before the first drive).</summary>
        public float[] GetMeasuredControls(SeatedHandSide side)
        {
            var buffer = side == SeatedHandSide.Left ? _leftMeasuredControls : _rightMeasuredControls;
            return buffer == null ? null : (float[])buffer.Clone();
        }

        void DriveMeasured(GameIntegrationAdapter gameAdapter, SeatedHandSide side, ref float[] buffer, ref bool hasMeasured)
        {
            bool measured = side == SeatedHandSide.Left ? gameAdapter.LeftMeasured : gameAdapter.RightMeasured;
            if (!measured)
            {
                // freshness cleared on null/invalid/duplicate/loss: the rig
                // must not be fed a stale filtered output as fresh measurement
                hasMeasured = false;
                return;
            }

            // GLM-H07-013 rework 8: the drive path consumes ONLY the frame's
            // DECLARED typed payload — the official IDs the source itself
            // declared at the H03 seam, never a positional reconstruction.
            // The filtered pose arrays stay display-only; the one checked
            // JointLayoutBridge conversion is the single path into the
            // 27-slot legacy enumeration. A frame without declared IDs is
            // display-only by construction and never drives the rig.
            var declared = gameAdapter.GetFilteredTypedPayload(side);
            if (declared == null)
            {
                hasMeasured = false;       // display-only frame: fail closed for rig driving
                return;
            }

            var legacySlots = new PublicJointSample[Tracking.JointLayoutBridge.LegacySlotCount];
            var check = Tracking.JointLayoutBridge.ToLegacySlots(declared, legacySlots);
            if (!check.Ok)
            {
                hasMeasured = false;       // bridge refusal (wrong length, sentinel, mislabelled): fail closed
                return;
            }

            var bridgedPoses = new Pose[Tracking.JointLayoutBridge.LegacySlotCount];
            var bridgedValidity = new bool[Tracking.JointLayoutBridge.LegacySlotCount];
            for (int slot = 1; slot <= Tracking.JointLayoutBridge.PublicCount; slot++)
            {
                bridgedPoses[slot] = legacySlots[slot].Value;
                bridgedValidity[slot] = legacySlots[slot].Valid;
            }

            if (buffer == null) buffer = new float[20];

            // real consumer step: the retargeter converts the BRIDGED filtered
            // joint table into the rig's 20-control contract; invalid joints keep
            // the previous controls (fallback), never a fabricated pose
            HandJointRetargeter.FillControls(buffer, bridgedPoses, bridgedValidity, hasMeasured ? buffer : null);
            var driver = GetHand(side);
            if (driver != null) driver.SetControls(buffer);
            hasMeasured = true;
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