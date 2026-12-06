using UnityEngine;
using UnityEngine.XR;

namespace Neuralife.VirtualHand
{
    /// <summary>Displays measured XR poses and authorized routed wrist poses. The prefab is a direct child of its tracking space.</summary>
    [DefaultExecutionOrder(-10)]
    public sealed class ControllerHandPair : MonoBehaviour
    {
        public FirstPersonWrist leftWrist, rightWrist;
        public HandRigDriver leftHand, rightHand;
        public HandInputRouter inputRouter;
        [Tooltip("Optional. Defaults to the parent of this prefab, which must be the tracking origin.")]
        public Transform trackingOrigin;
        [Tooltip("Seated body midline: position is a point on the plane and right is its normal.")]
        public Transform sagittalPlane;
        // Keep the original serialized values stable. Authorized denotes a
        // routed software pose (MANUAL/REPLAY/INFERENCE/ASSISTANCE), never a
        // measured device pose.
        public enum PoseSource { Hidden = 0, Controller = 1, Mirror = 2, Tracked = 3, Authorized = 4 }
        public PoseSource LeftSource { get; private set; }
        public PoseSource RightSource { get; private set; }

        public struct GripSample
        {
            public Pose pose;
            public bool tracked;
            public float grip;
        }

        [SerializeField]
        private string seatedHandSettingsPlayerPrefsKey = SeatedHandSettingsPresenter.DefaultPlayerPrefsKey;

        readonly float[] leftControls = new float[20];
        readonly float[] rightControls = new float[20];

        private SeatedHandSide operatingHand = SeatedHandSide.Unspecified;
        private SeatedHandDisplayMode displayMode = SeatedHandDisplayMode.MeasuredHands;
        private bool hasSavedSeatedSettings;
        private float leftPhysicalGrip, rightPhysicalGrip;
        private PoseSource leftCandidate, rightCandidate;
        private bool mirrorFromTracked;
        private double samplesAt = double.NegativeInfinity;

        public bool TryGetPhysicalGrip(SeatedHandSide side, float maxAgeSeconds, out float grip)
        {
            grip = 0f;
            double age = Time.realtimeSinceStartupAsDouble - samplesAt;
            if (!isActiveAndEnabled || !(age >= 0 && age <= maxAgeSeconds)) return false;
            if (side == SeatedHandSide.Left && LeftSource == PoseSource.Controller) grip = leftPhysicalGrip;
            else if (side == SeatedHandSide.Right && RightSource == PoseSource.Controller) grip = rightPhysicalGrip;
            else return false;
            return !float.IsNaN(grip) && !float.IsInfinity(grip);
        }
        private SeatedHandSide pointingDisplayPresetSide = SeatedHandSide.Unspecified;

        void OnEnable()
        {
            SeatedHandSettings.PreferencesChanged += OnSeatedHandPreferencesChanged;
            ApplySavedSeatedSettings();
            if (!inputRouter)
                inputRouter = GetComponent<HandInputRouter>();
            Application.onBeforeRender += RefreshWristBeforeRender;
        }

        void OnDisable()
        {
            Application.onBeforeRender -= RefreshWristBeforeRender;
            SeatedHandSettings.PreferencesChanged -= OnSeatedHandPreferencesChanged;
            ClearInput();
        }

        internal void ClearInput()
        {
            samplesAt = double.NegativeInfinity;
            LeftSource = RightSource = leftCandidate = rightCandidate = PoseSource.Hidden;
            mirrorFromTracked = false;
            if (leftWrist) leftWrist.ApplyTrackedPose(Pose.identity, false);
            if (rightWrist) rightWrist.ApplyTrackedPose(Pose.identity, false);
        }

        bool CanRender => isActiveAndEnabled &&
            (!inputRouter || inputRouter.controllerPair != this || inputRouter.isActiveAndEnabled);

        void Update() => CaptureSamples(ReadGrip(XRNode.LeftHand), ReadGrip(XRNode.RightHand));

        void RefreshWristBeforeRender()
        {
            ApplyBeforeRenderWristSamples(ReadGrip(XRNode.LeftHand), ReadGrip(XRNode.RightHand));
        }

        /// <summary>Refresh only visual wrists, without committing or refreshing a finger candidate.</summary>
        public void ApplyBeforeRenderWristSamples(GripSample left, GripSample right)
        {
            if (CanRender)
                RenderWrists(left, right);
        }

        public void ApplyControllerSamples(GripSample left, GripSample right)
        {
            CaptureSamples(left, right);
            if (inputRouter && inputRouter.controllerPair == this)
                inputRouter.RouteInput(Time.deltaTime);
        }

        void CaptureSamples(GripSample left, GripSample right)
        {
            if (!CanRender) return;
            leftPhysicalGrip = left.grip;
            rightPhysicalGrip = right.grip;
            samplesAt = Time.realtimeSinceStartupAsDouble;
            RenderWrists(left, right);
            mirrorFromTracked = LeftSource == PoseSource.Tracked || RightSource == PoseSource.Tracked;
            leftCandidate = CaptureCandidate(SeatedHandSide.Left, LeftSource, leftHand, leftControls, left.grip, right.grip);
            rightCandidate = CaptureCandidate(SeatedHandSide.Right, RightSource, rightHand, rightControls, right.grip, left.grip);
        }

        internal bool CanRouteTracked(SeatedHandSide side) => CanRender && ShouldDisplayHand(side);

        internal bool CanRouteIntent(SeatedHandSide side) =>
            CanRender && (side == SeatedHandSide.Left ? leftCandidate : rightCandidate) == PoseSource.Controller;

        internal bool IsMirroringController(SeatedHandSide side, out SeatedHandSide other)
        {
            other = side == SeatedHandSide.Left ? SeatedHandSide.Right : SeatedHandSide.Left;
            return CanRouteIntent(other) &&
                (side == SeatedHandSide.Left ? leftCandidate : rightCandidate) == PoseSource.Mirror;
        }

        internal float[] GetControlCandidate(SeatedHandSide side)
        {
            if (!CanRender)
                return null;
            var source = side == SeatedHandSide.Left ? leftCandidate : rightCandidate;
            return source == PoseSource.Controller || (source == PoseSource.Mirror && !mirrorFromTracked)
                ? (side == SeatedHandSide.Left ? leftControls : rightControls) : null;
        }

        internal bool IsMirroringTracked(SeatedHandSide side, out SeatedHandSide other)
        {
            other = side == SeatedHandSide.Left ? SeatedHandSide.Right : SeatedHandSide.Left;
            return CanRender && mirrorFromTracked &&
                (side == SeatedHandSide.Left ? leftCandidate : rightCandidate) == PoseSource.Mirror;
        }

        void RenderWrists(GripSample left, GripSample right)
        {
            var origin = trackingOrigin ? trackingOrigin : transform.parent;
            LeftSource = RenderMeasured(SeatedHandSide.Left, left, origin, leftWrist);
            RightSource = RenderMeasured(SeatedHandSide.Right, right, origin, rightWrist);
            if (displayMode != SeatedHandDisplayMode.Mirror || !sagittalPlane || !origin) return;
            // A routed software wrist is already an independent command for
            // that side; the physical Mirror display preference must not
            // overwrite it with the opposite hand.
            if (CanMirrorMeasuredSide(LeftSource) &&
                RightSource != PoseSource.Authorized)
                RightSource = RenderMirror(SeatedHandSide.Right, leftWrist, origin, rightWrist);
            else if (CanMirrorMeasuredSide(RightSource) &&
                     LeftSource != PoseSource.Authorized)
                LeftSource = RenderMirror(SeatedHandSide.Left, rightWrist, origin, leftWrist);
            else
            {
                if (LeftSource == PoseSource.Hidden && leftWrist)
                    leftWrist.ApplyTrackedPose(Pose.identity, false);
                if (RightSource == PoseSource.Hidden && rightWrist)
                    rightWrist.ApplyTrackedPose(Pose.identity, false);
            }
        }

        static bool CanMirrorMeasuredSide(PoseSource source) =>
            source == PoseSource.Controller || source == PoseSource.Tracked;

        PoseSource RenderMeasured(SeatedHandSide side, GripSample sample, Transform origin, FirstPersonWrist wrist)
        {
            if (!wrist) return PoseSource.Hidden;
            wrist.trackingSpace = origin;
            // Explicit software output is an independent authorized pose;
            // a saved single-hand or Mirror display preference cannot hide it.
            if (inputRouter && inputRouter.isActiveAndEnabled &&
                inputRouter.controllerPair == this &&
                inputRouter.TryGetAuthorizedInputSnapshot(side,
                    out var routedSnapshot) &&
                routedSnapshot.Active && routedSnapshot.HasWrist &&
                routedSnapshot.WristSource != AuthorizedHandInputSource.Device &&
                routedSnapshot.WristSource != AuthorizedHandInputSource.FinalOutput &&
                wrist.ApplyCalibratedWristPose(new Pose(
                    routedSnapshot.WristPositionM,
                    routedSnapshot.WristRotationXyzw)))
                return PoseSource.Authorized;
            // A pending mirror is updated directly below. Avoid toggling its mesh twice.
            if (displayMode == SeatedHandDisplayMode.Mirror && sagittalPlane && origin &&
                operatingHand != SeatedHandSide.Unspecified && side != operatingHand) return PoseSource.Hidden;
            bool permitted = ShouldDisplayHand(side);
            if (permitted && inputRouter && inputRouter.controllerPair == this &&
                inputRouter.TryGetTrackedWrist(side, out var pose) && wrist.ApplyCalibratedWristPose(pose))
                return PoseSource.Tracked;
            var source = wrist.ApplyTrackedPose(sample.pose, sample.tracked && permitted)
                ? PoseSource.Controller : PoseSource.Hidden;
            // Single visibility authority: a side already owned by an admitted
            // software lane must stay renderable. Without this the pair hides
            // the rig the router is writing to, the rig drops out of the active
            // hierarchy and every authorized write is refused one frame later.
            // Visibility only - the returned source still reports what it was.
            if (permitted && inputRouter && inputRouter.controllerPair == this &&
                inputRouter.HasAdmittedSoftwareLane(side))
                wrist.ShowVisualsForSoftwareLane();
            return source;
        }

        PoseSource RenderMirror(SeatedHandSide side, FirstPersonWrist source, Transform origin, FirstPersonWrist target)
        {
            if (!target) return PoseSource.Hidden;
            var localWrist = new Pose(origin.InverseTransformPoint(source.transform.position),
                Quaternion.Inverse(origin.rotation) * source.transform.rotation);
            if (ContralateralWristPoseMath.TryDeriveFromTrackedOperatingWrist(localWrist, true, 0f, operatingHand, side,
                origin.InverseTransformPoint(sagittalPlane.position), origin.InverseTransformDirection(sagittalPlane.right),
                out var pose, out _, out _) && target.ApplyCalibratedWristPose(pose))
                return PoseSource.Mirror;
            target.ApplyTrackedPose(Pose.identity, false);
            return PoseSource.Hidden;
        }

        private void OnSeatedHandPreferencesChanged(string changedKey)
        {
            if (!string.Equals(changedKey, seatedHandSettingsPlayerPrefsKey, System.StringComparison.Ordinal))
                return;

            ApplySavedSeatedSettings();
        }

        private void ApplySavedSeatedSettings()
        {
            hasSavedSeatedSettings = false;
            operatingHand = SeatedHandSide.Unspecified;
            displayMode = SeatedHandDisplayMode.MeasuredHands;

            if (string.IsNullOrWhiteSpace(seatedHandSettingsPlayerPrefsKey) ||
                !PlayerPrefs.HasKey(seatedHandSettingsPlayerPrefsKey))
            {
                // With no saved profile, preserve the wrist offsets authored on the pair.
                return;
            }

            SeatedHandSettings settings = SeatedHandSettings.Load(seatedHandSettingsPlayerPrefsKey);
            if (settings.IsProtectedByNewerVersion)
            {
                // An unsupported future profile must not replace the current scene setup.
                return;
            }

            hasSavedSeatedSettings = true;
            operatingHand = settings.operatingHand;
            displayMode = settings.displayMode;

            // Keep the stored meter values and Euler degrees verbatim. FirstPersonWrist
            // retains its existing grip-relative axis convention and does not scale this offset.
            if (leftWrist)
            {
                leftWrist.wristPositionOffset = settings.leftWristOffset.translationMeters;
                leftWrist.wristRotationOffsetEuler = settings.leftWristOffset.rotationEulerDegrees;
            }

            if (rightWrist)
            {
                rightWrist.wristPositionOffset = settings.rightWristOffset.translationMeters;
                rightWrist.wristRotationOffsetEuler = settings.rightWristOffset.rotationEulerDegrees;
            }
        }

        private bool ShouldDisplayHand(SeatedHandSide side)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;

            if (!hasSavedSeatedSettings || displayMode == SeatedHandDisplayMode.MeasuredHands)
                return true;

            return operatingHand == side;
        }

        public SeatedHandSide OperatingHand => operatingHand;
        public bool RequiresOperatingHand => displayMode != SeatedHandDisplayMode.MeasuredHands;

        /// <summary>Sets a transient visual-only pointing pose for one measured controller hand.</summary>
        public bool SetPointingDisplayPreset(SeatedHandSide side, bool enabled)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right) return false;
            if (enabled) pointingDisplayPresetSide = side;
            else if (pointingDisplayPresetSide == side) pointingDisplayPresetSide = SeatedHandSide.Unspecified;
            return true;
        }

        static GripSample ReadGrip(XRNode node)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            const InputTrackingState required = InputTrackingState.Position | InputTrackingState.Rotation;
            if (!device.isValid || !device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked ||
                !device.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) || (state & required) != required ||
                !device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 position) ||
                !device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rotation))
                return default;
            if (!device.TryGetFeatureValue(CommonUsages.grip, out float grip) || float.IsNaN(grip) || float.IsInfinity(grip)) grip = 0f;
            return new GripSample { pose = new Pose(position, rotation), tracked = true, grip = Mathf.Clamp01(grip) };
        }

        PoseSource CaptureCandidate(SeatedHandSide side, PoseSource source, HandRigDriver hand,
                                    float[] controls, float grip, float mirroredGrip)
        {
            if (source == PoseSource.Controller)
                return BuildGrip(side, hand, controls, grip) ? source : PoseSource.Hidden;
            if (source == PoseSource.Mirror && !mirrorFromTracked)
                return BuildGrip(SeatedHandSide.Unspecified, hand, controls, mirroredGrip) ? source : PoseSource.Hidden;
            return source;
        }

        bool BuildGrip(SeatedHandSide side, HandRigDriver hand, float[] controls, float grip)
        {
            if (!hand || float.IsNaN(grip) || float.IsInfinity(grip)) return false;
            var open = hand.ProfileOpen;
            var closed = hand.ProfileFist;
            if (open == null || closed == null) return false;
            for (int i = 0; i < controls.Length; i++)
            {
                float blend = Mathf.Clamp01(grip);
                if (side != SeatedHandSide.Unspecified && side == pointingDisplayPresetSide)
                {
                    int finger = i / 4;
                    int channel = i % 4;
                    blend = finger == 1 || channel == 3 ? 0f : (finger == 0 ? .30f : .68f);
                }
                controls[i] = Mathf.Lerp(open[i], closed[i], blend);
            }
            return true;
        }
    }
}
