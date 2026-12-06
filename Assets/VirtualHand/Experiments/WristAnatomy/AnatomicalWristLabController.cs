// GLM-H06-122: the operable anatomical wrist lab. A saved bilateral Elena
// scene where a person (or test) drives left/right FE, RU and forearm PS
// through the ACCEPTED AnatomicalWristMotionMapper and submits the composed
// quaternion via the accepted NeuralifeDemoController.SubmitWrist. The
// existing Router -> ControllerHandPair -> FirstPersonWrist chain applies
// every command; one-time scene setup only creates and initializes its output
// wrappers. SubmitWrist preserves all 20 finger channels, while this lab
// carries the current wrist position forward.
//
// Data contract (spec v1):
//   - angles in UI degrees, converted to radians internally;
//   - provenance MANUAL software command; the axis provenance is the
//     mapper's own label (bone-readback or software-reference), shown
//     verbatim per side;
//   - the display shows the Router-accepted pose and the actual Elena wrist
//     Transform readback separately beside the target, with residuals;
//   - invalid input (nonfinite, out of the mapper's ROM cone) is REJECTED
//     before any submit; the previously accepted pose stays untouched.
using System;
using UnityEngine;
using Neuralife.VirtualHand.H06;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy
{
    public sealed class AnatomicalWristLabController : MonoBehaviour
    {
        [Tooltip("The demo controller owning the accepted SubmitWrist path.")]
        public NeuralifeDemoController demo;

        [Tooltip("Axis provenance label for the mappers (spec: explicit " +
                 "software-reference/bone-readback calibration label).")]
        public string axisProvenance =
            AnatomicalWristMotionMapper.ProvenanceSoftwareReference;

        public const string RootName = "AnatomicalWristLabRoot";
        public const string DisplayRootName = "WristDisplay";
        static readonly Vector3 InitialLeftWristPositionM =
            new Vector3(-0.08f, 0.03f, 0f);
        static readonly Vector3 InitialRightWristPositionM =
            new Vector3(0.08f, 0.03f, 0f);

        sealed class SideState
        {
            // UI degrees (the operator's unit); converted on submit
            public double FlexionExtDeg;
            public double RadialUlnarDeg;
            public double PronationSupDeg;
            public AnatomicalWristMotionMapper Mapper;
            public Quaternion NeutralLocal;
            public bool HasNeutral;
            public AnatomicalWristPose? LastAccepted;
            public Vector3? LastAcceptedPositionM;
            public Quaternion? LastAcceptedRotation;
            public long LastAcceptedEpoch;
            public long LastAcceptedRevision;
            public double LastAcceptedTimestampS;
            public bool ReadbackPending;
            public long PendingAfterEpoch;
            public long PendingAfterRevision;
            public double PendingAfterTimestampS;
            public AnatomicalWristPose? LastActual;
            public Vector3? LastActualPositionM;
            public Quaternion? LastActualRotation;
            public string RouterReadbackStatus = "unavailable";
            public string LastRefusal = "none";
        }

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();
        SeatedHandSide _nextSide = SeatedHandSide.Right;
        ControllerHandPair _wristPair;
        HandInputRouter _inputRouter;
        Transform _trackingOrigin;
        bool _wristOutputReady;

        long _sequence;

        // ---- saved-lab scene identity (runtime-visible so PlayMode tests
        // can load and self-heal without an editor dependency) ----
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/AnatomicalWristLab.unity";

        void Awake()
        {
            if (demo == null)
                demo = GetComponent<NeuralifeDemoController>();
            EnsureWristOutputPath();
        }

        /// <summary>
        /// Connects the saved Elena rigs to the existing ControllerHandPair
        /// wrist presenter. The presenter consumes the routed Host/Router
        /// pose. Command submissions never write a hand or wrist Transform;
        /// only one-time setup creates and initializes the output wrappers.
        /// Idempotent so older saved lab scenes can repair their wiring.
        /// </summary>
        public bool EnsureWristOutputPath()
        {
            if (_wristOutputReady && _wristPair != null &&
                _wristPair.isActiveAndEnabled)
                return true;

            if (demo == null)
                demo = GetComponent<NeuralifeDemoController>();
            var router = GetComponent<HandInputRouter>();
            if (demo == null || router == null)
                return false;

            _inputRouter = router;
            _trackingOrigin = transform;
            EnsureInitialBilateralLayout();
            _wristPair = GetComponent<ControllerHandPair>();
            if (_wristPair == null)
                _wristPair = gameObject.AddComponent<ControllerHandPair>();

            if ((router.controllerPair != null &&
                 router.controllerPair != _wristPair) ||
                (_wristPair.inputRouter != null &&
                 _wristPair.inputRouter != router))
                return false;

            var leftWrist = EnsureWristOutput(SeatedHandSide.Left);
            var rightWrist = EnsureWristOutput(SeatedHandSide.Right);
            if (leftWrist == null || rightWrist == null ||
                (_wristPair.leftWrist != null &&
                 _wristPair.leftWrist != leftWrist) ||
                (_wristPair.rightWrist != null &&
                 _wristPair.rightWrist != rightWrist))
                return false;

            // Leave leftHand/rightHand untouched: MANUAL finger control still
            // goes through the existing Router and HandRigDriver path.
            _wristPair.trackingOrigin = _trackingOrigin;
            _wristPair.inputRouter = router;
            _wristPair.leftWrist = leftWrist;
            _wristPair.rightWrist = rightWrist;
            router.controllerPair = _wristPair;

            CaptureNeutralIfMissing(SeatedHandSide.Left, leftWrist);
            CaptureNeutralIfMissing(SeatedHandSide.Right, rightWrist);
            _wristOutputReady = _left.HasNeutral && _right.HasNeutral;
            return _wristOutputReady;
        }

        void EnsureInitialBilateralLayout()
        {
            // The saved r1 scene placed both prefab instances at the origin.
            // Establish a one-time bilateral starting layout before creating
            // wrappers. Once either wrapper exists, every later operation
            // preserves the operator's current wrist position.
            var leftOutput = transform.Find("ElenaHand_L_WristOutput");
            var rightOutput = transform.Find("ElenaHand_R_WristOutput");
            var leftHand = FindHand(SeatedHandSide.Left);
            var rightHand = FindHand(SeatedHandSide.Right);
            var left = leftOutput != null ? leftOutput : leftHand;
            var right = rightOutput != null ? rightOutput : rightHand;
            if (left == null || right == null ||
                (left.localPosition - right.localPosition).sqrMagnitude > 1e-8f)
                return;
            if (leftOutput == null)
                leftHand.localPosition = InitialLeftWristPositionM;
            if (rightOutput == null)
                rightHand.localPosition = InitialRightWristPositionM;
        }

        Transform FindHand(SeatedHandSide side)
        {
            string name = side == SeatedHandSide.Left
                ? "ElenaHand_L" : "ElenaHand_R";
            var direct = transform.Find(name);
            if (direct != null)
                return direct;
            var wrapper = transform.Find(name + "_WristOutput");
            return wrapper != null ? wrapper.Find(name) : null;
        }

        FirstPersonWrist EnsureWristOutput(SeatedHandSide side)
        {
            var hand = FindHand(side);
            if (hand == null)
                return null;

            string wrapperName = hand.name + "_WristOutput";
            var wrapper = transform.Find(wrapperName);
            if (wrapper == null)
            {
                Vector3 worldPosition = hand.position;
                Quaternion worldRotation = hand.rotation;
                var wrapperObject = new GameObject(wrapperName);
                wrapper = wrapperObject.transform;
                wrapper.SetParent(transform, false);
                wrapper.SetPositionAndRotation(worldPosition, worldRotation);
                wrapper.localScale = Vector3.one;
            }

            if (hand.parent != wrapper)
                hand.SetParent(wrapper, true);

            var wrist = wrapper.GetComponent<FirstPersonWrist>();
            if (wrist == null)
                wrist = wrapper.gameObject.AddComponent<FirstPersonWrist>();
            wrist.trackingSpace = _trackingOrigin;
            wrist.visualRoot = hand;
            return wrist;
        }

        void CaptureNeutralIfMissing(SeatedHandSide side,
                                    FirstPersonWrist wrist)
        {
            var state = Side(side);
            if (state.HasNeutral || wrist == null || _trackingOrigin == null)
                return;
            state.NeutralLocal = Quaternion.Inverse(_trackingOrigin.rotation) *
                                 wrist.transform.rotation;
            state.HasNeutral = IsFinite(state.NeutralLocal);
        }

        AnatomicalWristMotionMapper MapperFor(SeatedHandSide side)
        {
            var state = Side(side);
            if (state.Mapper != null)
                return state.Mapper;
            if (!state.HasNeutral)
                return null;
            var wristSide = side == SeatedHandSide.Left
                ? WristSide.Left : WristSide.Right;
            var calibration = AnatomicalWristCalibration.Neutral(wristSide);
            calibration.NeutralLocal = state.NeutralLocal;
            state.Mapper = new AnatomicalWristMotionMapper(
                calibration, axisProvenance);
            return state.Mapper;
        }

        /// <summary>Reads the current Elena rig root Transform in
        /// tracking-origin coordinates. This is a real presenter output
        /// readback, not the authorized-input snapshot; the write remains in
        /// the existing ControllerHandPair/FirstPersonWrist path.</summary>
        public bool TryGetActualWristPose(SeatedHandSide side, out Pose pose)
        {
            if (!TryGetWristTransformPose(side, out pose))
                return false;
            var wrist = side == SeatedHandSide.Left
                ? _wristPair.leftWrist : _wristPair.rightWrist;
            return wrist.visualRoot != null &&
                   wrist.visualRoot.gameObject.activeInHierarchy;
        }

        bool TryGetWristTransformPose(SeatedHandSide side, out Pose pose)
        {
            pose = default;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;
            if (!_wristOutputReady || _wristPair == null ||
                _trackingOrigin == null)
                return false;
            var wrist = side == SeatedHandSide.Left
                ? _wristPair.leftWrist : _wristPair.rightWrist;
            if (wrist == null)
                return false;
            Vector3 position = _trackingOrigin.InverseTransformPoint(
                wrist.transform.position);
            Quaternion rotation = Quaternion.Inverse(_trackingOrigin.rotation) *
                                  wrist.transform.rotation;
            if (!IsFinite(position) || !IsFinite(rotation))
                return false;
            pose = new Pose(position, rotation);
            return true;
        }

        /// <summary>Reads the final routed wrist pose and the routed version
        /// of its source lane through the existing authorized input snapshot.</summary>
        bool TryGetRoutedWristPose(SeatedHandSide side, out Pose pose,
            out AuthorizedHandInputSource source, out long epoch,
            out long revision, out double timestampS)
        {
            pose = default;
            source = default;
            epoch = revision = 0;
            timestampS = 0d;
            if (demo == null || _inputRouter == null ||
                !_inputRouter.isActiveAndEnabled ||
                !demo.TryGetSnapshot(side, out var snapshot) ||
                !snapshot.Active || !snapshot.HasWrist)
                return false;

            source = snapshot.WristSource;
            if (source == AuthorizedHandInputSource.FinalOutput ||
                !TryGetLaneSnapshot(snapshot, source, out var sourceLane))
            {
                source = default;
                return false;
            }

            pose = new Pose(snapshot.WristPositionM,
                snapshot.WristRotationXyzw);
            epoch = sourceLane.RoutedEpoch;
            revision = sourceLane.RoutedRevision;
            timestampS = sourceLane.TimestampS;
            return true;
        }

        static bool TryGetLaneSnapshot(AuthorizedHandInputSnapshot snapshot,
            AuthorizedHandInputSource source,
            out AuthorizedHandInputLaneSnapshot lane)
        {
            lane = default;
            var lanes = snapshot.Lanes;
            if (lanes == null)
                return false;
            for (int i = 0; i < lanes.Length; i++)
            {
                if (lanes[i].Source != source)
                    continue;
                lane = lanes[i];
                return true;
            }
            return false;
        }

        /// <summary>Returns the current MANUAL wrist pose from the authorized
        /// Router snapshot, including its accepted epoch and revision.</summary>
        public bool TryGetManualRouterWristPose(SeatedHandSide side,
            out Pose pose, out long epoch, out long revision)
        {
            pose = default;
            epoch = revision = 0;
            if (!TryGetRoutedWristPose(side, out pose,
                    out var source, out epoch, out revision, out _) ||
                source != AuthorizedHandInputSource.Manual ||
                !IsFinite(pose.position) || !IsFinite(pose.rotation))
                return false;
            return true;
        }

        bool TryGetCurrentWristPosition(SeatedHandSide side,
                                       out Vector3 position)
        {
            position = default;
            if (TryGetRoutedWristPose(side, out var routed,
                    out _, out _, out _, out _) && IsFinite(routed.position))
            {
                position = routed.position;
                return true;
            }
            if (TryGetWristTransformPose(side, out var actual))
            {
                position = actual.position;
                return true;
            }
            return false;
        }

        bool RefreshRouterReadback(SeatedHandSide side)
        {
            var state = Side(side);
            var mapper = MapperFor(side);
            if (mapper == null || demo == null ||
                !TryGetRoutedWristPose(side, out var routedPose,
                    out var source, out long epoch, out long revision,
                    out double timestampS))
            {
                state.RouterReadbackStatus = "no active MANUAL wrist output";
                if (state.ReadbackPending)
                    state.LastRefusal = "readback-pending";
                return false;
            }
            if (source != AuthorizedHandInputSource.Manual)
            {
                state.RouterReadbackStatus = "active " + source + " wrist output";
                if (state.ReadbackPending)
                    state.LastRefusal = "readback-pending";
                return false;
            }
            if (!IsFinite(routedPose.position) || !IsFinite(routedPose.rotation))
            {
                state.RouterReadbackStatus = "invalid Router wrist readback";
                return false;
            }
            if (state.ReadbackPending && epoch == state.PendingAfterEpoch &&
                revision <= state.PendingAfterRevision)
            {
                state.RouterReadbackStatus = string.Format(
                    "MANUAL pending after {0}:{1} @ {2:F3}s",
                    state.PendingAfterEpoch, state.PendingAfterRevision,
                    state.PendingAfterTimestampS);
                state.LastRefusal = "readback-pending";
                return false;
            }
            bool wasPending = state.ReadbackPending;
            state.LastAccepted = mapper.DecomposePose(
                routedPose.rotation);
            state.LastAcceptedPositionM = routedPose.position;
            state.LastAcceptedRotation = routedPose.rotation;
            state.LastAcceptedEpoch = epoch;
            state.LastAcceptedRevision = revision;
            state.LastAcceptedTimestampS = timestampS;
            state.RouterReadbackStatus = string.Format(
                "MANUAL {0}:{1} @ {2:F3}s", epoch, revision, timestampS);
            state.ReadbackPending = false;
            if (wasPending)
                state.LastRefusal = "none";
            return true;
        }

        void RefreshActualReadback(SeatedHandSide side)
        {
            var state = Side(side);
            var mapper = MapperFor(side);
            if (mapper == null)
                return;
            if (!TryGetActualWristPose(side, out var pose))
            {
                state.LastActual = null;
                state.LastActualPositionM = null;
                state.LastActualRotation = null;
                return;
            }
            state.LastActual = mapper.DecomposePose(pose.rotation);
            state.LastActualPositionM = pose.position;
            state.LastActualRotation = pose.rotation;
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(Quaternion value) =>
            IsFinite(value.x) && IsFinite(value.y) &&
            IsFinite(value.z) && IsFinite(value.w);

        static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        /// <summary>r1: the saved scene may predate the yaw-180 display
        /// pose — heal it idempotently (the TextMesh readable face is
        /// local -Z, the capture camera sits at +Z).</summary>
        public static void EnsureDisplayFacing(Transform display)
        {
            if (display != null)
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
        }

        /// <summary>Idempotent build-settings registration for the lab
        /// scene.</summary>
        public static void EnsureInSceneBuildSettings()
        {
#if UNITY_EDITOR
            var enabled = new System.Collections.Generic.List<
                UnityEditor.EditorBuildSettingsScene>(
                UnityEditor.EditorBuildSettings.scenes);
            if (!enabled.Exists(s => s.path == LabScenePath))
            {
                enabled.Add(new UnityEditor.EditorBuildSettingsScene(
                    LabScenePath, true));
                UnityEditor.EditorBuildSettings.scenes = enabled.ToArray();
            }
#endif
        }

        SideState Side(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _left : _right;

        static NeuralifeDemoController.DemoHand Hand(SeatedHandSide side) =>
            side == SeatedHandSide.Left
                ? NeuralifeDemoController.DemoHand.Left
                : NeuralifeDemoController.DemoHand.Right;

        /// <summary>Which side the NEXT submission drives (bilateral lab).</summary>
        public void SetNextSide(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left || side == SeatedHandSide.Right)
                _nextSide = side;
        }

        public SeatedHandSide NextSide => _nextSide;

        /// <summary>Sets the three anatomical channels for the CURRENT side
        /// (degrees, operator unit) WITHOUT submitting; SubmitNext does the
        /// authorized submission. Nonfinite input is refused here.</summary>
        public bool SetAnatomicalAngles(double flexionExtDeg,
            double radialUlnarDeg, double pronationSupDeg)
        {
            var s = Side(_nextSide);
            if (!IsFinite(flexionExtDeg) || !IsFinite(radialUlnarDeg) ||
                !IsFinite(pronationSupDeg))
            {
                s.LastRefusal = "nonfinite-angle";
                return false;
            }
            s.FlexionExtDeg = flexionExtDeg;
            s.RadialUlnarDeg = radialUlnarDeg;
            s.PronationSupDeg = pronationSupDeg;
            return true;
        }

        static bool IsFinite(double d) =>
            !double.IsNaN(d) && !double.IsInfinity(d);

        /// <summary>
        /// Submits the CURRENT side's anatomical pose through the accepted
        /// chain: mapper (calibrated axes, ROM cone) -> composed quaternion
        /// -> demo.SubmitWrist (preserving the 20 finger channels and taking
        /// the current wrist position). Returns false with LastRefusal on any
        /// invalid input; the previous accepted pose stays untouched.
        /// </summary>
        public bool SubmitNext()
        {
            if (demo == null)
            {
                Side(_nextSide).LastRefusal = "demo-controller-missing";
                return false;
            }
            var s = Side(_nextSide);
            try
            {
                if (!EnsureWristOutputPath())
                {
                    s.LastRefusal = "wrist-output-path-unavailable";
                    return false;
                }
                var mapper = MapperFor(_nextSide);
                if (mapper == null)
                {
                    s.LastRefusal = "wrist-calibration-unavailable";
                    return false;
                }
                if (!TryGetCurrentWristPosition(_nextSide,
                                                out Vector3 positionM))
                {
                    s.LastRefusal = "wrist-position-unavailable";
                    return false;
                }
                var pose = new AnatomicalWristPose
                {
                    PronationSupinationRad =
                        s.PronationSupDeg * Math.PI / 180.0,
                    FlexionExtensionRad =
                        s.FlexionExtDeg * Math.PI / 180.0,
                    RadialUlnarRad = s.RadialUlnarDeg * Math.PI / 180.0,
                };
                // ROM validation happens INSIDE ComposeCommand
                // (ArgumentOutOfRangeException on violation) — surface it
                // as a typed refusal instead of an exception.
                Quaternion command = mapper.ComposeCommand(pose);
                long priorEpoch = s.LastAcceptedEpoch;
                long priorRevision = s.LastAcceptedRevision;
                double priorTimestampS = s.LastAcceptedTimestampS;
                if (TryGetRoutedWristPose(_nextSide, out _, out _,
                        out long routedEpoch, out long routedRevision,
                        out double routedTimestampS))
                {
                    priorEpoch = routedEpoch;
                    priorRevision = routedRevision;
                    priorTimestampS = routedTimestampS;
                }
                // Preserve the position read from the authorized Router
                // output (or the current Elena wrist if no routed pose exists).
                bool ok = demo.SubmitWrist(
                    Hand(_nextSide), positionM, command);
                if (!ok)
                {
                    s.LastRefusal = "submit-wrist-refused";
                    return false;
                }
                _sequence++;
                // The authorized Router may publish asynchronously. Keep the
                // previous readback until a newer source revision appears.
                s.PendingAfterEpoch = priorEpoch;
                s.PendingAfterRevision = priorRevision;
                s.PendingAfterTimestampS = priorTimestampS;
                s.ReadbackPending = true;
                s.LastRefusal = "readback-pending";
                if (RefreshRouterReadback(_nextSide))
                    s.LastRefusal = "none";
                return true;
            }
            catch (ArgumentOutOfRangeException ex)
            {
                s.LastRefusal = "rom-violation: " + ex.ParamName;
                return false;
            }
            catch (ArgumentException ex)
            {
                s.LastRefusal = "invalid-calibration: " + ex.ParamName;
                return false;
            }
        }

        /// <summary>Neutral reset for ONE side (the calibrated neutral
        /// quaternion, zero angles) — submitted through the same path.</summary>
        public bool ResetSide(SeatedHandSide side)
        {
            SetNextSide(side);
            var s = Side(side);
            s.FlexionExtDeg = 0;
            s.RadialUlnarDeg = 0;
            s.PronationSupDeg = 0;
            s.Mapper = null; // re-arm with a fresh neutral calibration
            return SubmitNext();
        }

        /// <summary>Saves the CURRENT side's angles into a named slot
        /// (the operator's pose memory; the accepted quaternion is NOT
        /// re-decoded — the degrees are the truth).</summary>
        public bool SavePose(SeatedHandSide side, out string slotId)
        {
            var s = Side(side);
            slotId = side + "-pose-" + _sequence;
            _saved[slotId] = (s.FlexionExtDeg, s.RadialUlnarDeg,
                s.PronationSupDeg);
            return true;
        }

        /// <summary>Restores a saved pose onto the CURRENT side and
        /// submits it through the authorized path. Unknown slots are
        /// refused.</summary>
        public bool RestorePose(SeatedHandSide side, string slotId)
        {
            if (string.IsNullOrEmpty(slotId) ||
                !_saved.TryGetValue(slotId, out var pose))
            {
                Side(side).LastRefusal = "unknown-slot";
                return false;
            }
            SetNextSide(side);
            SetAnatomicalAngles(pose.Item1, pose.Item2, pose.Item3);
            return SubmitNext();
        }

        readonly System.Collections.Generic.Dictionary<string,
            (double, double, double)> _saved =
            new System.Collections.Generic.Dictionary<string,
                (double, double, double)>();

        /// <summary>The target angles of the CURRENT side (degrees).</summary>
        public (double Fe, double Ru, double Ps) Targets(SeatedHandSide side)
        {
            var s = Side(side);
            return (s.FlexionExtDeg, s.RadialUlnarDeg, s.PronationSupDeg);
        }

        /// <summary>The last anatomical pose accepted in the MANUAL Router
        /// output (nullable before the first accepted submission).</summary>
        public AnatomicalWristPose? AcceptedReadback(SeatedHandSide side) =>
            Side(side).LastAccepted;

        /// <summary>The last MANUAL pose accepted by the Router, retained for
        /// diagnostics if that lane later becomes inactive.</summary>
        public bool TryGetLastAcceptedWristPose(SeatedHandSide side,
            out Pose pose, out long epoch, out long revision)
        {
            pose = default;
            epoch = revision = 0;
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;
            var state = Side(side);
            epoch = state.LastAcceptedEpoch;
            revision = state.LastAcceptedRevision;
            if (state.LastAcceptedPositionM == null ||
                state.LastAcceptedRotation == null)
                return false;
            pose = new Pose(state.LastAcceptedPositionM.Value,
                            state.LastAcceptedRotation.Value);
            return true;
        }

        /// <summary>The anatomical pose sampled from Elena's presented wrist
        /// Transform, distinct from the Router acceptance.</summary>
        public AnatomicalWristPose? ActualReadback(SeatedHandSide side) =>
            Side(side).LastActual;

        public string RouterReadbackStatus(SeatedHandSide side) =>
            Side(side).RouterReadbackStatus;

        public string LastRefusal(SeatedHandSide side) =>
            Side(side).LastRefusal;

        /// <summary>The mapper's axis provenance for a side
        /// (bone-readback or software-reference).</summary>
        public string AxisProvenance(SeatedHandSide side)
        {
            var m = Side(side).Mapper;
            return m != null ? m.Provenance : axisProvenance;
        }

        /// <summary>
        /// r1: the scene REFRESHES ITS OWN display every frame from the
        /// readable status — a person watching the scene sees their input
        /// land immediately, no test pushes text anywhere.
        /// </summary>
        TextMesh _display;

        void Update()
        {
            if (!_wristOutputReady)
                EnsureWristOutputPath();
            RefreshRouterReadback(SeatedHandSide.Left);
            RefreshRouterReadback(SeatedHandSide.Right);
            RefreshActualReadback(SeatedHandSide.Left);
            RefreshActualReadback(SeatedHandSide.Right);
            if (_display == null)
            {
                var root = GameObject.Find(RootName);
                if (root == null) return;
                var t = root.transform.Find(DisplayRootName);
                if (t == null) return;
                _display = t.GetComponent<TextMesh>();
                if (_display == null) return;
                EnsureDisplayFacing(t);
            }
            _display.text = ReadableStatus();
        }

        /// <summary>
        /// One readable block per side keeps the command, authorized routed
        /// input, actual rig Transform and their pose error distinct.
        /// </summary>
        public string ReadableStatus()
        {
            var l = ReadableSide(SeatedHandSide.Left);
            var r = ReadableSide(SeatedHandSide.Right);
            return "anatomical wrist lab (MANUAL software command; software rig only)\n" + l
                 + "\n" + r;
        }

        string ReadableSide(SeatedHandSide side)
        {
            var s = Side(side);
            var acc = s.LastAccepted;
            string accepted = acc != null
                ? string.Format("FE {0:F1} RU {1:F1} PS {2:F1} deg, residual {3:F4} rad",
                    acc.Value.FlexionExtensionRad * 180.0 / Math.PI,
                    acc.Value.RadialUlnarRad * 180.0 / Math.PI,
                    acc.Value.PronationSupinationRad * 180.0 / Math.PI,
                    acc.Value.ResidualRad)
                : "none yet";
            string actual = s.LastActual != null &&
                            s.LastActualPositionM != null
                ? string.Format("FE {0:F1} RU {1:F1} PS {2:F1} deg at ({3:F3}, {4:F3}, {5:F3}) m",
                    s.LastActual.Value.FlexionExtensionRad * 180.0 / Math.PI,
                    s.LastActual.Value.RadialUlnarRad * 180.0 / Math.PI,
                    s.LastActual.Value.PronationSupinationRad * 180.0 / Math.PI,
                    s.LastActualPositionM.Value.x,
                    s.LastActualPositionM.Value.y,
                    s.LastActualPositionM.Value.z)
                : "unavailable";
            string error = s.LastAcceptedRotation != null &&
                           s.LastActualRotation != null &&
                           s.LastAcceptedPositionM != null &&
                           s.LastActualPositionM != null
                ? string.Format("{0:F2} deg / {1:F2} mm",
                    Quaternion.Angle(s.LastAcceptedRotation.Value,
                        s.LastActualRotation.Value),
                    Vector3.Distance(s.LastAcceptedPositionM.Value,
                        s.LastActualPositionM.Value) * 1000f)
                : "unavailable";
            return string.Format(
                "{0}: CMD FE {1:F1} RU {2:F1} PS {3:F1} deg | AUTH INPUT {4}: {5}\n" +
                "  RIG ACTUAL (Elena wrist Transform, software): {6} " +
                "| actual-auth error: {7} " +
                "| axes: {8} | refusal: {9}",
                side, s.FlexionExtDeg, s.RadialUlnarDeg, s.PronationSupDeg,
                s.RouterReadbackStatus, accepted, actual, error,
                AxisProvenance(side), s.LastRefusal);
        }
    }
}
