using System;
using Neuralife.VirtualHand.Control.Synergy;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>The only control writer on routed rigs. Tracked input precedes controller fallback.</summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Hand Input Router")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-5)]
    public sealed class HandInputRouter : MonoBehaviour
    {
        public ControllerHandPair controllerPair;
        [SerializeField] XRHandsPoseProvider trackedSource;
        public XRHandsPoseProvider TrackedSource => trackedSource;

        [Tooltip("Additional providers in increasing priority order; untracked inputs have no contact authority.")]
        public IHandPoseProvider[] providers;

        internal HandSynergyInputProvider IntentSource { get; set; }

        sealed class Side
        {
            public HandRigDriver Driver;
            public IHandPoseProvider Provider;
            public long Epoch, Revision, Writes;
            public int WrittenFrame = -1;
            public bool ControllerPose;
        }

        readonly Side _left = new Side(), _right = new Side();

        /// <summary>One notification per accepted/revoked hand epoch, including changes within one poll.</summary>
        public event Action<SeatedHandSide, long, bool> TrackingChanged;

        public IHandPoseProvider ActiveProviderLeft => _left.Provider;
        public IHandPoseProvider ActiveProviderRight => _right.Provider;

        public long ControlWrites(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _left.Writes : side == SeatedHandSide.Right ? _right.Writes : 0;

        public void ConfigureControllerSource(ControllerHandPair pair, XRHandsPoseProvider provider)
        {
            if (trackedSource || !pair || !provider || (controllerPair && controllerPair != pair))
                throw new ArgumentException("Expected the owning pair and an unused tracked source slot.");
            controllerPair = pair;
            trackedSource = provider;
        }

        public void ConfigureTrackedReplay(XRHandsPoseProvider provider, HandRigDriver left, HandRigDriver right)
        {
            if (trackedSource || controllerPair || !provider || !left || !right || left == right ||
                !left.IsMirrored || right.IsMirrored)
                throw new ArgumentException("Expected an unused router, a tracked source, and distinct left/right rigs.");
            if (!BindDrivers(left, right))
                throw new InvalidOperationException("A rig already has a control writer.");
            trackedSource = provider;
        }

        void Awake() => EnsureDrivers();

        void OnDisable()
        {
            LoseTracked(SeatedHandSide.Left, _left);
            LoseTracked(SeatedHandSide.Right, _right);
            _left.Provider = _right.Provider = null;
            _left.ControllerPose = _right.ControllerPose = false;
        }

        void OnDestroy()
        {
            if (_left.Driver) _left.Driver.ReleaseControlWriter(this);
            if (_right.Driver) _right.Driver.ReleaseControlWriter(this);
        }

        void EnsureDrivers()
        {
            if (_left.Driver || _right.Driver)
                return;
            if (!controllerPair)
                controllerPair = GetComponent<ControllerHandPair>();
            if (controllerPair)
            {
                if (controllerPair.leftHand && controllerPair.rightHand)
                    BindDrivers(controllerPair.leftHand, controllerPair.rightHand);
                return;
            }

            HandRigDriver left = null, right = null;
            foreach (var driver in GetComponentsInChildren<HandRigDriver>(true))
            {
                if (driver.IsMirrored) left = driver;
                else right = driver;
            }
            BindDrivers(left, right);
        }

        bool BindDrivers(HandRigDriver left, HandRigDriver right)
        {
            if (left && (left == right || !left.TryClaimControlWriter(this)))
                return false;
            if (right && !right.TryClaimControlWriter(this))
            {
                if (left) left.ReleaseControlWriter(this);
                return false;
            }
            _left.Driver = left;
            _right.Driver = right;
            return true;
        }

        void Update() => RouteInput(Time.deltaTime);

        /// <summary>Route once per accepted tracking sample. BeforeRender only refreshes wrists.</summary>
        public void RouteInput(float deltaTime)
        {
            if (!isActiveAndEnabled)
                return;
            EnsureDrivers();
            ApplySide(SeatedHandSide.Left, _left, deltaTime);
            ApplySide(SeatedHandSide.Right, _right, deltaTime);
        }

        internal bool TryGetTrackedWrist(SeatedHandSide side, out Pose pose)
        {
            pose = default;
            if (!isActiveAndEnabled || !trackedSource ||
                !trackedSource.TryGetAcceptedFrame(side, out var frame, out _, out _) ||
                !frame.wristPositionValid || !frame.wristRotationValid)
                return false;
            pose = new Pose(frame.wristPosition, frame.wristRotation);
            return true;
        }

        internal bool TryGetRoutedFrame(SeatedHandSide side, out HandTrackingFrame frame,
                                        out long epoch, out long revision, out bool measured)
        {
            frame = default;
            epoch = revision = 0;
            measured = false;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;
            var route = side == SeatedHandSide.Left ? _left : _right;
            if (!isActiveAndEnabled || !route.Driver || !route.Driver.isActiveAndEnabled ||
                !trackedSource || route.Epoch == 0 ||
                (controllerPair && !controllerPair.CanRouteTracked(side)) ||
                !trackedSource.TryGetAcceptedFrame(side, out frame, out epoch, out revision) ||
                route.Epoch != epoch || route.Revision != revision)
                return false;

            measured = trackedSource.IsMeasuredFrame(frame);
            return true;
        }

        internal bool IsFreshRoutedSample(SeatedHandSide side)
        {
            var route = side == SeatedHandSide.Left ? _left : _right;
            return trackedSource && route.WrittenFrame == Time.frameCount &&
                trackedSource.IsTypedPayloadValid(side);
        }

        void ApplySide(SeatedHandSide side, Side route, float dt)
        {
            var driver = route.Driver;
            if (driver && driver.isActiveAndEnabled && trackedSource &&
                (!controllerPair || controllerPair.CanRouteTracked(side)) &&
                trackedSource.TryGetAcceptedFrame(side, out _, out long epoch, out long revision))
            {
                if (route.Epoch != epoch)
                    LoseTracked(side, route);
                if (route.Revision != revision &&
                    driver.ApplyRoutedControls(this, trackedSource.GetPose(side)))
                {
                    route.Writes++;
                    route.Revision = revision;
                    route.WrittenFrame = Time.frameCount;
                    route.Provider = trackedSource;
                    route.ControllerPose = false;
                    if (route.Epoch == 0)
                    {
                        route.Epoch = epoch;
                        TrackingChanged?.Invoke(side, epoch, true);
                    }
                }
                if (route.Epoch != 0)
                    return;
            }

            LoseTracked(side, route);
            if (!driver || !driver.isActiveAndEnabled)
            {
                route.ControllerPose = false;
                return;
            }

            if (IntentSource != null && (!controllerPair || controllerPair.CanRouteIntent(side)))
            {
                var intent = IntentSource.GetPose(side);
                if (intent != null)
                {
                    if (!SameControls(intent, driver.LastControls) && driver.ApplyRoutedControls(this, intent))
                        route.Writes++;
                    route.Provider = IntentSource;
                    route.ControllerPose = false;
                    return;
                }
            }

            if (controllerPair)
            {
                var controls = controllerPair.GetControlCandidate(side);
                if (controllerPair.IsMirroringTracked(side, out var operating) && trackedSource)
                    controls = trackedSource.GetPose(operating);
                else if (IntentSource != null && controllerPair.IsMirroringController(side, out operating))
                    controls = IntentSource.GetPose(operating) ?? controls;

                if (controls != null)
                {
                    if ((!route.ControllerPose || !SameControls(controls, driver.LastControls)) &&
                        driver.ApplyRoutedControls(this, controls))
                        route.Writes++;
                    route.ControllerPose = true;
                    return;
                }
                route.ControllerPose = false;
            }

            for (int i = (providers?.Length ?? 0) - 1; i >= 0; i--)
            {
                var provider = providers[i];
                if (provider == null || provider == trackedSource || !provider.IsActive)
                    continue;
                if (!driver.SmoothRoutedControls(this, provider.GetPose(side), 0.08f, dt))
                    continue;
                route.Provider = provider;
                route.Writes++;
                return;
            }
        }

        static bool SameControls(float[] first, float[] second)
        {
            for (int i = 0; i < first.Length; i++)
                if (first[i] != second[i])
                    return false;
            return true;
        }

        void LoseTracked(SeatedHandSide side, Side route)
        {
            long epoch = route.Epoch;
            route.Epoch = route.Revision = 0;
            route.WrittenFrame = -1;
            route.Provider = null;
            if (epoch != 0)
                TrackingChanged?.Invoke(side, epoch, false);
        }
    }
}
