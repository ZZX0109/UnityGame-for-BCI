using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Control.Synergy;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Tracking;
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
    ///   2. Use the host and input router already on the prefab root.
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

        readonly BimanualGraspCoordinator _grasps = new BimanualGraspCoordinator();
        /// <summary>Read-only view of the single grasp authority, for the R20 demo state panel.</summary>
        public BimanualGraspCoordinator GraspCoordinator => _grasps;
        readonly List<FingerContactEvent> _graspFrame = new List<FingerContactEvent>();
        int _graspResetMask;
        readonly List<GraspTransition> _graspTransitions = new List<GraspTransition>();

        readonly FingerContactStateMachine _contacts = new FingerContactStateMachine();

        /// <summary>Opt in only for ADL vessel practice, after clearing the previous trial.</summary>
        public void ConfigureVesselContinuation(bool enabled)
        {
            if (_grasps.TryGetOwner(1, out _) || _grasps.TryGetOwner(2, out _))
                throw new InvalidOperationException("Release both vessels before changing continuation policy.");
            _grasps.ConfigureVesselContinuation(1, enabled);
            _grasps.ConfigureVesselContinuation(2, enabled);
        }

        // Convex Collider.ClosestPoint returns the input itself inside a solid.
        // This opt-in must be selected before routing the first observation.
        internal void UseColliderSurfaceContacts()
        {
            if (AttachedTrackedSource != null) throw new InvalidOperationException("Already routing");
            _contacts.EnterThreshold = 0f;
            _contacts.ExitThreshold = .004f;
        }
        readonly ContactSide _leftContact = new ContactSide(), _rightContact = new ContactSide();
        double _contactTime;
        bool _deterministicReplayContactsAuthorized;
        internal const float ManualContactEnterM = 0.001f;
        internal const float ManualContactExitM = 0.004f;

        sealed class ContactSide
        {
            public long Epoch;
            public AuthorizedHandInputGrant ManualGrant;
            public readonly long[] LastEpoch = new long[5];
            public readonly long[] LastSample = new long[5];
            public readonly bool[] NeedsSeparation = new bool[5];
            public readonly bool[] Eligible = new bool[5];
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

        void OnDisable()
        {
            ClearIntent();
            inputRouter?.RevokeAllAuthorizedInput();
            RevokeContacts();
        }

        void LateUpdate() => FlushGraspFrame();

        /// <summary>Install an explicit, versioned basis before submitting model predictions. Null disables the input.</summary>
        public void ConfigureIntent(TextAsset frozenBasis)
        {
            if (!inputRouter)
                throw new InvalidOperationException("The host has no hand input router.");
            ClearIntent();
            inputRouter.IntentSource = frozenBasis == null ? null :
                new HandSynergyInputProvider(HandSynergyBasis.Load(frozenBasis));
        }

        /// <summary>Submit on Unity's main thread. Sequence numbers must increase per side for the configured source.</summary>
        public bool TrySubmitIntent(SeatedHandSide side, long sequence, float[] user, float[] assistance,
                                    float authority, out HandSynergyDecodeResult result)
        {
            result = null;
            return _enabled && isActiveAndEnabled && inputRouter && inputRouter.isActiveAndEnabled &&
                inputRouter.IntentSource != null &&
                inputRouter.IntentSource.TrySubmit(side, sequence, user, assistance, authority, out result);
        }

        public void ClearIntent(SeatedHandSide side)
        {
            inputRouter?.IntentSource?.Clear(side);
            inputRouter?.ClearIntentLanes(side);
        }

        void ClearIntent()
        {
            ClearIntent(SeatedHandSide.Left);
            ClearIntent(SeatedHandSide.Right);
        }

        /// <summary>
        /// Issues an unforgeable capability for one stable MANUAL or REPLAY
        /// producer. DEVICE remains exclusive to SetTrackedSource with trusted
        /// device attestation; INFERENCE and ASSISTANCE remain on the intent
        /// path and are deliberately refused here.
        /// </summary>
        public bool TryAuthorizeSoftwareInput(
            AuthorizedHandInputSource source, string sourceId,
            out AuthorizedHandInputGrant grant,
            out AuthorizedHandInputDecision decision)
        {
            grant = null;
            if (!_enabled || !isActiveAndEnabled || !inputRouter ||
                !inputRouter.isActiveAndEnabled)
            {
                decision = new AuthorizedHandInputDecision(false,
                    AuthorizedHandInputRefusal.HostDisabled,
                    "The VirtualHandHost and production router must both be enabled.");
                return false;
            }
            return inputRouter.TryAuthorizeSoftwareInput(
                source, sourceId, out grant, out decision);
        }

        /// <summary>
        /// Admits a software frame for the next production router tick. This
        /// method never writes a rig or wrist transform directly.
        /// </summary>
        public bool TrySubmitAuthorizedInput(
            AuthorizedHandInputGrant grant, in AuthorizedHandInputFrame frame,
            out AuthorizedHandInputDecision decision)
        {
            if (!_enabled || !isActiveAndEnabled || !inputRouter ||
                !inputRouter.isActiveAndEnabled)
            {
                decision = new AuthorizedHandInputDecision(false,
                    AuthorizedHandInputRefusal.HostDisabled,
                    "The VirtualHandHost and production router must both be enabled.");
                return false;
            }
            return inputRouter.TrySubmitAuthorizedInput(grant, frame, out decision);
        }

        /// <summary>
        /// Ends one side without revoking the producer capability. Recovery
        /// requires a strictly newer epoch for that hand.
        /// </summary>
        public bool EndAuthorizedInput(AuthorizedHandInputGrant grant,
                                       SeatedHandSide side)
        {
            return _enabled && isActiveAndEnabled && inputRouter &&
                   inputRouter.EndAuthorizedInput(grant, side);
        }

        /// <summary>Revokes a producer and clears both hand lanes it owns.</summary>
        public bool RevokeAuthorizedInput(AuthorizedHandInputGrant grant)
        {
            return inputRouter && inputRouter.RevokeAuthorizedInput(grant);
        }

        public bool TryGetAuthorizedInputSnapshot(
            SeatedHandSide side, out AuthorizedHandInputSnapshot snapshot)
        {
            snapshot = default;
            return inputRouter &&
                   inputRouter.TryGetAuthorizedInputSnapshot(side, out snapshot);
        }

        /// <summary>
        /// Attach a source expressed in this host's tracking-origin space. Only the device
        /// integration may opt into contact by attesting a measured source.
        /// </summary>
        public void SetTrackedSource(ITrackedJointSource source, bool trustedDevice = false)
        {
            if (!inputRouter || !inputRouter.TrackedSource)
                throw new InvalidOperationException("The host has no tracked input provider.");

            if (trustedDevice)
                inputRouter.TrackedSource.SetMeasuredSource(source);
            else
                inputRouter.TrackedSource.SetSource(source);
            SynchronizeContacts();
        }

        /// <summary>The tracked source currently attached, or null.</summary>
        public ITrackedJointSource AttachedTrackedSource =>
            inputRouter && inputRouter.TrackedSource
                ? inputRouter.TrackedSource.AttachedSource : null;

        /// <summary>
        /// Detach <paramref name="source"/> only when it is provably the
        /// attached, non-measured source. Returns false and changes nothing
        /// otherwise — in particular a trusted device route is never cleared
        /// by a presentation-layer mode switch. Callers must treat false as
        /// "I do not own this route" and refuse, not retry with a blind clear.
        /// </summary>
        public bool TryDetachTrackedSource(ITrackedJointSource source)
        {
            if (source == null || !inputRouter || !inputRouter.TrackedSource)
                return false;
            if (!ReferenceEquals(inputRouter.TrackedSource.AttachedSource, source))
                return false;
            if (inputRouter.TrackedSource.AttachedSourceIsMeasured)
                return false;
            SetTrackedSource(null, trustedDevice: false);
            return true;
        }

        void Update()
        {
            if (!_enabled)
                return;

            SynchronizeContacts();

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
            if (!_enabled)
            {
                ClearIntent();
                // A disabled Host must invalidate every outstanding software
                // capability; re-enabling requires a fresh grant and epoch.
                inputRouter?.RevokeAllAuthorizedInput();
            }
            if (inputRouter)
            {
                inputRouter.enabled = _enabled;
                if (inputRouter.controllerPair)
                {
                    if (!_enabled)
                    {
                        inputRouter.controllerPair.ClearInput();
                        RevokeContacts();
                    }
                    // The pair owns control input, but the Host still owns rig
                    // enablement: several production scenes ship with the hand
                    // visual roots disabled and rely on the Host to bring them
                    // up. Skipping this here left such scenes with inactive rigs
                    // that no production write could ever reach.
                    ApplyHandActive(_enabled);
                    return;
                }
            }
            if (!_enabled)
                RevokeContacts();
            ApplyHandActive(_enabled);
        }

        void ApplyHandActive(bool active)
        {
            if (_leftHand)
                _leftHand.gameObject.SetActive(active);
            if (_rightHand)
                _rightHand.gameObject.SetActive(active);
        }

        /// <summary>Get a freshly routed, Host-authorized frame for a contact query.</summary>
        public bool TryGetContactFrame(SeatedHandSide side, out HandTrackingFrame frame,
                                       out long epoch, out long revision)
        {
            if (_enabled && isActiveAndEnabled && inputRouter &&
                inputRouter.TryGetRoutedFrame(side, out frame, out epoch, out revision, out bool measured) &&
                IsContactAuthorized(frame, measured) && inputRouter.IsFreshRoutedSample(side))
                return true;

            frame = default;
            epoch = revision = 0;
            return false;
        }

        /// <summary>
        /// Internal experiment seam for deterministic offline replay. The Host
        /// remains the authority gate: only a routed, non-mirrored source that
        /// declares the exact "replay" provenance can pass, and replay can
        /// never be submitted as ExternalTruth. Production integrations cannot
        /// access this internal opt-in and still require SetTrackedSource(...,
        /// trustedDevice: true) plus a source-declared device frame.
        /// </summary>
        internal void AuthorizeDeterministicReplayContacts(bool authorized)
        {
            if (_deterministicReplayContactsAuthorized == authorized)
                return;
            _deterministicReplayContactsAuthorized = authorized;
            SynchronizeContacts();
        }

        internal bool SetManualGraspContactGrant(AuthorizedHandInputGrant grant,
            bool articulatedWrist = false)
        {
            if (!inputRouter || (grant != null && (!_enabled || !isActiveAndEnabled)) ||
                !inputRouter.SetManualFinePinchGrant(grant, articulatedWrist))
                return false;
            SynchronizeContacts();
            return true;
        }

        internal bool TryGetManualGraspObservation(SeatedHandSide side,
            AuthorizedHandInputGrant grant, out long epoch, out long revision, out double timestamp)
        {
            epoch = revision = 0;
            timestamp = 0d;
            return _enabled && isActiveAndEnabled && inputRouter &&
                inputRouter.TryGetRoutedManualFinePinch(side, grant, out epoch, out revision,
                    out timestamp);
        }

        /// <summary>
        /// Feed one collision observation per finger and accepted measurement. The caller supplies
        /// world contact geometry; the host supplies its own monotonic decision timestamp.
        /// </summary>
        public bool SubmitFingerContact(in FingerContactSample sample, long epoch, long revision) =>
            SubmitFingerContact(sample, epoch, revision, null);

        internal bool SubmitManualGraspContact(in FingerContactSample sample, long epoch,
            long revision, AuthorizedHandInputGrant grant) =>
            grant != null && SubmitFingerContact(sample, epoch, revision, grant);

        internal bool SubmitReplaySurfaceContact(in FingerContactSample sample, long epoch, long revision) =>
            SubmitFingerContact(sample, epoch, revision, null, surfaceReplay: true);

        bool SubmitFingerContact(in FingerContactSample sample, long epoch, long revision,
            AuthorizedHandInputGrant manualGrant, bool surfaceReplay = false)
        {
            if ((uint)sample.Hand > (uint)FingerContactHand.Right ||
                (uint)sample.Finger > (uint)FingerContactFinger.Little)
                return false;

            var side = sample.Hand == FingerContactHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
            var contact = side == SeatedHandSide.Left ? _leftContact : _rightContact;
            SynchronizeContacts();
            if (_graspResetMask != 0)
                FlushGraspFrame();
            long activeEpoch, activeRevision;
            bool manual = manualGrant != null;
            if (manual)
            {
                if (sample.TruthSource != FingerContactTruthSource.InferredContact ||
                    !TryGetManualGraspObservation(side, manualGrant, out activeEpoch,
                                                        out activeRevision, out _))
                    return false;
            }
            else
            {
                if (!TryGetContactFrame(side, out HandTrackingFrame activeFrame,
                    out activeEpoch, out activeRevision))
                    return false;
                bool replay = string.Equals(activeFrame.inputSource, "replay", StringComparison.Ordinal);
                if ((replay && sample.TruthSource == FingerContactTruthSource.ExternalTruth) ||
                    (surfaceReplay && (!replay || !_deterministicReplayContactsAuthorized ||
                                       sample.TruthSource != FingerContactTruthSource.InferredContact)))
                    return false;
            }
            if (epoch != activeEpoch || revision != activeRevision ||
                contact.ManualGrant != manualGrant)
                return false;

            int finger = (int)sample.Finger;
            if (!contact.Eligible[finger] ||
                contact.LastEpoch[finger] == epoch && contact.LastSample[finger] == revision)
                return false;
            // Epoch and revision jointly identify the accepted observation.
            // Consuming malformed geometry as well as valid geometry prevents
            // repeated decisions for one observation and avoids a restarted
            // source being rejected merely because its revision counter reset.
            contact.LastEpoch[finger] = epoch;
            contact.LastSample[finger] = revision;
            if (!sample.Valid)
            {
                // Measured contacts can gain opposition as the operator adjusts the grip.
                // A revoked input source still has to separate before re-arming.
                CancelFinger(sample.Hand, sample.Finger, contact, requireSeparation: !manual && !surfaceReplay);
                return false;
            }
            if (!Finite(sample.SignedDistance) || !Finite(sample.Point) || !Finite(sample.Normal))
            {
                CancelFinger(sample.Hand, sample.Finger, contact);
                return false;
            }
            bool surfaceContact = manual || surfaceReplay;
            float exitThreshold = surfaceContact ? ManualContactExitM : _contacts.ExitThreshold;
            if (contact.NeedsSeparation[finger])
            {
                if (sample.SignedDistance >= exitThreshold)
                    contact.NeedsSeparation[finger] = false;
                return false;
            }

            var admitted = sample;
            admitted.Time = NextContactTime();
            int priorCount = _contacts.Events.Count;
            _contacts.Step(admitted, surfaceContact ? ManualContactEnterM : _contacts.EnterThreshold,
                exitThreshold);
            ConsumeGraspContacts(priorCount);
            return true;
        }

        public FingerContactEvent[] DrainFingerContactEvents() => _contacts.DrainEvents();

        /// <summary>Read ownership after submitting the current observation's contact samples.</summary>
        public bool TryGetGraspOwner(int objectId, out FingerContactHand hand) =>
            TryGetGraspOwner(objectId, out hand, out _);

        public bool TryGetGraspOwner(int objectId, out FingerContactHand hand, out GraspMode mode)
        {
            SynchronizeContacts();
            FlushGraspFrame();
            return _grasps.TryGetOwner(objectId, out hand, out mode);
        }

        internal bool CompletingThumbExit(FingerContactHand hand,int id) =>
            _contacts.CompletingExit(hand,FingerContactFinger.Thumb,id);

        // Revoke only the owner whose current observation lost physical support.
        // The existing separation gate prevents immediate re-grasp on stale contacts.
        public void NotifyPhysicalSlip(int objectId, FingerContactHand hand, long epoch)
        {
            if (!TryGetGraspOwner(objectId, out var owner) || owner != hand)
                return;
            var side = hand == FingerContactHand.Left ? _leftContact : _rightContact;
            if (epoch <= 0 || side.Epoch != epoch)
                return;
            RevokeContactSide(hand, side);
            FlushGraspFrame();
        }

        public GraspTransition[] DrainGraspTransitions()
        {
            // A source can disappear without another geometry sample. Refresh
            // contact authorization here so a consumer draining transitions
            // observes the resulting Cancel/Release in the same call.
            SynchronizeContacts();
            FlushGraspFrame();
            var result = _graspTransitions.ToArray();
            _graspTransitions.Clear();
            return result;
        }

        void ConsumeGraspContacts(int start)
        {
            for (int i = start; i < _contacts.Events.Count; i++)
                _graspFrame.Add(_contacts.Events[i]);
        }

        void FlushGraspFrame()
        {
            if (_graspFrame.Count != 0)
            {
                _graspTransitions.AddRange(_grasps.ConsumeAuthorizedFrame(_graspFrame));
                _graspFrame.Clear();
            }

            if ((_graspResetMask & 1) != 0)
                _graspTransitions.AddRange(_grasps.ResetHand(FingerContactHand.Left));
            if ((_graspResetMask & 2) != 0)
                _graspTransitions.AddRange(_grasps.ResetHand(FingerContactHand.Right));
            _graspResetMask = 0;
        }

        void SynchronizeContacts()
        {
            SynchronizeContactSide(SeatedHandSide.Left, FingerContactHand.Left, _leftContact, out _leftFrame);
            SynchronizeContactSide(SeatedHandSide.Right, FingerContactHand.Right, _rightContact, out _rightFrame);
        }

        void SynchronizeContactSide(SeatedHandSide side, FingerContactHand hand, ContactSide contact,
                                    out HandTrackingFrame frame)
        {
            frame = default;
            long epoch = 0;
            var manualGrant = inputRouter ? inputRouter.ManualFinePinchGrant : null;
            bool manual = TryGetManualGraspObservation(side, manualGrant, out epoch,
                out _, out _);
            if (!manual && _enabled && isActiveAndEnabled && inputRouter &&
                inputRouter.TryGetRoutedFrame(side, out var accepted, out long routedEpoch, out _, out bool measured))
            {
                frame = accepted;
                if (IsContactAuthorized(accepted, measured))
                    epoch = routedEpoch;
            }

            if (!manual)
                manualGrant = null;
            if (contact.Epoch != 0 && (epoch != contact.Epoch || contact.ManualGrant != manualGrant))
                RevokeContactSide(hand, contact);
            contact.Epoch = epoch;
            contact.ManualGrant = manualGrant;
            if (epoch == 0)
                return;

            for (var finger = FingerContactFinger.Thumb; finger <= FingerContactFinger.Little; finger++)
            {
                int index = (int)finger;
                bool eligible = manual || HasContactJoints(frame, finger);
                if (contact.Eligible[index] && !eligible)
                    CancelFinger(hand, finger, contact);
                contact.Eligible[index] = eligible;
            }
        }

        void RevokeContacts()
        {
            RevokeContactSide(FingerContactHand.Left, _leftContact);
            RevokeContactSide(FingerContactHand.Right, _rightContact);
            _leftFrame = _rightFrame = default;
            FlushGraspFrame();
        }

        void RevokeContactSide(FingerContactHand hand, ContactSide contact)
        {
            if (contact.Epoch == 0)
                return;
            int priorCount = _contacts.Events.Count;
            _contacts.CancelHand(hand, NextContactTime());
            ConsumeGraspContacts(priorCount);
            _graspResetMask |= 1 << (int)hand;
            for (int i = 0; i < contact.Eligible.Length; i++)
            {
                contact.NeedsSeparation[i] = true;
                contact.Eligible[i] = false;
            }
            contact.Epoch = 0;
            contact.ManualGrant = null;
        }

        void CancelFinger(FingerContactHand hand, FingerContactFinger finger, ContactSide contact,
                          bool requireSeparation = true)
        {
            int priorCount = _contacts.Events.Count;
            _contacts.CancelHand(hand, finger, NextContactTime());
            ConsumeGraspContacts(priorCount);
            if (requireSeparation)
                contact.NeedsSeparation[(int)finger] = true;
        }

        double NextContactTime()
        {
            _contactTime = Math.Max(Time.realtimeSinceStartupAsDouble, _contactTime + 1e-9);
            return _contactTime;
        }

        static bool HasContactJoints(in HandTrackingFrame frame, FingerContactFinger finger)
        {
            int tip = (int)TrackedJoint.ThumbTip + 5 * (int)finger;
            return frame.wristPositionValid && frame.wristRotationValid && frame.jointValidity != null &&
                frame.jointValidity.Length >= tip &&
                frame.jointValidity[tip - 2] && frame.jointValidity[tip - 1];
        }

        bool IsContactAuthorized(in HandTrackingFrame frame, bool measured) =>
            measured || _deterministicReplayContactsAuthorized && !frame.isMirrored &&
            string.Equals(frame.inputSource, "replay", StringComparison.Ordinal);

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);

        public HandRigDriver GetHand(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _leftHand : _rightHand;
    }
}
