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

        // Per-producer providers retain accepted epoch/sequence watermarks
        // while the active Router slot is cleared during a mode switch.
        readonly Dictionary<string, HandSynergyInputProvider> _synergyIntentProviders =
            new Dictionary<string, HandSynergyInputProvider>(StringComparer.Ordinal);
        readonly Dictionary<string, HandDirectIntentInputProvider> _directIntentProviders =
            new Dictionary<string, HandDirectIntentInputProvider>(StringComparer.Ordinal);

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
        readonly ContactSide _leftContact = new ContactSide(), _rightContact = new ContactSide();
        double _contactTime;
        bool _deterministicReplayContactsAuthorized;

        sealed class ContactSide
        {
            public long Epoch;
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

        /// <summary>
        /// Install an unbound provider for legacy latent submissions. Typed
        /// model frames require the overload that binds expectedSourceId.
        /// Null disables the input.
        /// </summary>
        public void ConfigureIntent(TextAsset frozenBasis) =>
            ConfigureIntent(frozenBasis, null);

        /// <summary>
        /// Install the existing Synergy provider. Bind an identity before
        /// submitting versioned model frames; the unbound overload is retained
        /// for legacy latent callers only.
        /// </summary>
        public void ConfigureIntent(TextAsset frozenBasis, string expectedSourceId)
        {
            if (!inputRouter)
                throw new InvalidOperationException("The host has no hand input router.");
            if (frozenBasis == null)
            {
                ClearIntent();
                inputRouter.IntentSource = null;
                return;
            }

            // Build and validate the replacement completely before clearing
            // the active provider. A malformed basis must not destroy the
            // last accepted model stream or its sequence watermarks.
            var basis = HandSynergyBasis.Load(frozenBasis);
            string identity = string.IsNullOrWhiteSpace(expectedSourceId)
                ? "hand-synergy" : expectedSourceId.Trim();
            string identityKind = string.IsNullOrWhiteSpace(expectedSourceId) ? "unbound" : "bound";
            string key = identityKind + ":" + identity.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
                identity + HandSynergyInputProvider.BasisFingerprint(basis);
            bool isNewProvider = !_synergyIntentProviders.TryGetValue(key,
                out var provider);
            if (isNewProvider)
            {
                provider = new HandSynergyInputProvider(basis,
                    string.IsNullOrWhiteSpace(expectedSourceId) ? null : identity);
            }

            ClearIntent();
            inputRouter.IntentSource = null;
            if (isNewProvider)
                _synergyIntentProviders.Add(key, provider);
            provider.Clear(SeatedHandSide.Left);
            provider.Clear(SeatedHandSide.Right);
            inputRouter.IntentSource = provider;
        }

        /// <summary>
        /// Select the single existing Router intent slot for bounded H05
        /// software-solver proposals. This installs a provider; it creates no
        /// additional Host, Router or rig writer.
        /// </summary>
        public void ConfigureDirectControlIntent(string sourceId, string producerVersion)
        {
            if (!inputRouter)
                throw new InvalidOperationException("The host has no hand input router.");
            if (string.IsNullOrWhiteSpace(sourceId) ||
                string.IsNullOrWhiteSpace(producerVersion))
                throw new ArgumentException("Solver identity and version are required.");
            ClearIntent();
            inputRouter.IntentSource = null;
            string normalizedSourceId = sourceId.Trim();
            string normalizedVersion = producerVersion.Trim();
            string key = normalizedSourceId.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
                normalizedSourceId + ":" +
                normalizedVersion.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" +
                normalizedVersion;
            if (!_directIntentProviders.TryGetValue(key, out var provider))
            {
                provider = new HandDirectIntentInputProvider(sourceId, producerVersion);
                _directIntentProviders.Add(key, provider);
            }
            provider.Clear(SeatedHandSide.Left);
            provider.Clear(SeatedHandSide.Right);
            inputRouter.IntentSource = provider;
        }

        /// <summary>Legacy latent submission retained for existing integrations.</summary>
        public bool TrySubmitIntent(SeatedHandSide side, long sequence, float[] user, float[] assistance,
                                    float authority, out HandSynergyDecodeResult result)
        {
            result = null;
            var provider = inputRouter != null
                ? inputRouter.IntentSource as HandSynergyInputProvider : null;
            return _enabled && isActiveAndEnabled && inputRouter && inputRouter.isActiveAndEnabled &&
                provider != null &&
                provider.TrySubmit(side, sequence, user, assistance, authority, out result);
        }

        /// <summary>Submit an H15 versioned frame through the installed Synergy provider.</summary>
        public bool TrySubmitModelIntent(LowDimensionalIntentFrame frame,
            out HandSynergyDecodeResult result, out IntentFrameRefusal refusal)
        {
            result = null;
            if (frame == null)
            {
                refusal = IntentFrameRefusal.NullFrame;
                return false;
            }
            refusal = IntentFrameRefusal.ProviderUnavailable;
            if (!_enabled || !isActiveAndEnabled || !inputRouter ||
                !inputRouter.isActiveAndEnabled)
                return false;
            var provider = inputRouter.IntentSource as HandSynergyInputProvider;
            if (provider == null)
                return false;
            if (!provider.HasExpectedSourceIdentity)
            {
                refusal = IntentFrameRefusal.SourceIdentityNotBound;
                return false;
            }
            return provider.TrySubmitModelFrame(frame, out result, out refusal);
        }

        /// <summary>Submit an H05 bounded solver result through the installed direct provider.</summary>
        public bool TrySubmitControlProposal(DirectControlProposalFrame frame,
            out DirectControlProposalRefusal refusal)
        {
            refusal = frame == null ? DirectControlProposalRefusal.NullFrame :
                DirectControlProposalRefusal.ProviderUnavailable;
            if (!_enabled || !isActiveAndEnabled || !inputRouter ||
                !inputRouter.isActiveAndEnabled)
                return false;
            var provider = inputRouter.IntentSource as HandDirectIntentInputProvider;
            if (provider == null)
                return false;
            return provider.TrySubmit(frame, out refusal);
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

        /// <summary>
        /// Feed one collision observation per finger and accepted measurement. The caller supplies
        /// world contact geometry; the host supplies its own monotonic decision timestamp.
        /// </summary>
        public bool SubmitFingerContact(in FingerContactSample sample, long epoch, long revision)
        {
            if ((uint)sample.Hand > (uint)FingerContactHand.Right ||
                (uint)sample.Finger > (uint)FingerContactFinger.Little)
                return false;

            var side = sample.Hand == FingerContactHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
            var contact = side == SeatedHandSide.Left ? _leftContact : _rightContact;
            SynchronizeContacts();
            if (_graspResetMask != 0)
                FlushGraspFrame();
            if (!TryGetContactFrame(side, out HandTrackingFrame activeFrame,
                                    out long activeEpoch, out long activeRevision) ||
                epoch != activeEpoch || revision != activeRevision)
                return false;
            if (string.Equals(activeFrame.inputSource, "replay", StringComparison.Ordinal) &&
                sample.TruthSource == FingerContactTruthSource.ExternalTruth)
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
                CancelFinger(sample.Hand, sample.Finger, contact);
                return false;
            }
            if (!Finite(sample.SignedDistance) || !Finite(sample.Point) || !Finite(sample.Normal))
            {
                CancelFinger(sample.Hand, sample.Finger, contact);
                return false;
            }
            if (contact.NeedsSeparation[finger])
            {
                if (sample.SignedDistance >= _contacts.ExitThreshold)
                    contact.NeedsSeparation[finger] = false;
                return false;
            }

            var admitted = sample;
            admitted.Time = NextContactTime();
            int priorCount = _contacts.Events.Count;
            _contacts.Step(admitted);
            ConsumeGraspContacts(priorCount);
            return true;
        }

        public FingerContactEvent[] DrainFingerContactEvents() => _contacts.DrainEvents();

        /// <summary>Read ownership after submitting the current observation's contact samples.</summary>
        public bool TryGetGraspOwner(int objectId, out FingerContactHand hand)
        {
            SynchronizeContacts();
            FlushGraspFrame();
            return _grasps.TryGetOwner(objectId, out hand);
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
            if (_enabled && isActiveAndEnabled && inputRouter &&
                inputRouter.TryGetRoutedFrame(side, out var accepted, out long routedEpoch, out _, out bool measured))
            {
                frame = accepted;
                if (IsContactAuthorized(accepted, measured))
                    epoch = routedEpoch;
            }

            if (contact.Epoch != 0 && epoch != contact.Epoch)
                RevokeContactSide(hand, contact);
            contact.Epoch = epoch;
            if (epoch == 0)
                return;

            for (var finger = FingerContactFinger.Thumb; finger <= FingerContactFinger.Little; finger++)
            {
                int index = (int)finger;
                bool eligible = HasContactJoints(frame, finger);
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
        }

        void CancelFinger(FingerContactHand hand, FingerContactFinger finger, ContactSide contact)
        {
            int priorCount = _contacts.Events.Count;
            _contacts.CancelHand(hand, finger, NextContactTime());
            ConsumeGraspContacts(priorCount);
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
