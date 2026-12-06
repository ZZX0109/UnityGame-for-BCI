using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand.H06;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    /// <summary>
    /// R20 unified demonstration entry point. The scene hosts ONLY this
    /// controller; the production chain is loaded additively from the already
    /// authored PhysicalGraspLab scene, so no second Host / Router / Executor
    /// is ever created. Modes switch the way the SAME chain is driven; they
    /// never swap in a new implementation.
    ///
    /// Joint Control uses the authorized MANUAL ingress (grant -> framed
    /// submission -> production Router -> Composer -> single HandRigDriver
    /// write). It does NOT call HandRigDriver.SetControls or touch bones.
    /// Physical / In-Hand replay use the existing lab drivers. Keyboard
    /// Prototype uses the H12 positioned-contact ingress (software/manual
    /// only) and is explicitly not ten-finger typing.
    /// </summary>
    // Submit the held MANUAL frame before HandInputRouter (-5) consumes the
    // frame for this tick; otherwise the later submit invalidates the just-
    // published final readback after every route.
    [DefaultExecutionOrder(-6)]
    [DisallowMultipleComponent]
    public sealed class NeuralifeDemoController : MonoBehaviour
    {
        public enum DemoMode
        {
            JointControl = 0,
            PhysicalGraspReplay = 1,
            InHandManipulationReplay = 2,
            KeyboardPrototype = 3,
        }

        public enum DemoHand { Left = 0, Right = 1 }

        const string LabScenePath = "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        const string ManualSourceId = "r20.demo.manual";

        [SerializeField] DemoMode _startMode = DemoMode.JointControl;

        public DemoMode CurrentMode { get; private set; }
        public bool LabReady { get; private set; }
        /// <summary>Current human-readable state, also painted on the on-screen panel.</summary>
        public string Status => _status;
        public string KeyboardText => _ingress != null ? _ingress.Text : string.Empty;
        public AuthorizedHandInputGrant ManualGrant => _grant;

        VirtualHandHost _host;
        ControllerHandPair _controllerPair;
        PhysicalGraspLabDriver _physicalLab;
        InHandManipulationLabDriver _stage2;
        PhysicalGraspExecutor _executor;
        AuthorizedHandInputGrant _grant;
        long _epoch;
        long _revision;
        const double TimestampTieBreakSeconds = 1e-6;
        // Keep the true monotonic clock value for accepted frames. Only add a
        // tiny tie-breaker when two submissions for the SAME side observe the
        // exact same clock reading; never add revision-scaled time every tick.
        readonly double[] _lastManualTimestampS =
            { double.NegativeInfinity, double.NegativeInfinity };
        int _keyboardStep;
        KeyboardContactIngress _ingress;
        KeyboardLabSceneDriver _keyboardDriver;
        GameObject _keyboardRoot;

        readonly float[] _leftControls = OpenControls();
        readonly float[] _rightControls = OpenControls();
        // GLM-H06-110: wrist state is SIDE-SPECIFIC — R20's Host/Router
        // support independent wrist frames per hand, so sharing one target
        // between both hands silently mirrored a left-only wrist onto the
        // right (and vice versa).
        readonly Vector3[] _wristPositions = new Vector3[2];
        readonly Quaternion[] _wristRotations =
            { Quaternion.identity, Quaternion.identity };
        readonly bool[] _wristSetPerSide = new bool[2];
        // H06-111 software-reference calibrations. These remain separate per
        // hand and are serialized so a future validated forearm adapter can
        // replace the axes/neutral without changing the authorized write path.
        // The current Elena prefab has no forearm bone, so these values are
        // never labeled as anatomical measurements.
        [SerializeField] AnatomicalWristCalibration _leftWristCalibration =
            AnatomicalWristCalibration.Neutral(WristSide.Left);
        [SerializeField] AnatomicalWristCalibration _rightWristCalibration =
            AnatomicalWristCalibration.Neutral(WristSide.Right);
        readonly AnatomicalWristMotionMapper[] _wristMappers =
            new AnatomicalWristMotionMapper[2];
        readonly string[] _wristMapperErrors = new string[2];
        // r5 (hour15-recheck): the sliders edit a DRAFT, never the accepted
        // cache — StreamHeldPose re-submits the cache every frame, so a
        // slider drag without Apply must not surface in the authorized path.
        // Only SubmitWrist's accept branch writes the cache.
        readonly Vector3[] _draftWristPositions = new Vector3[2];
        readonly AnatomicalWristPose[] _draftWristChannels =
            new AnatomicalWristPose[2];
        int _lastSubmitFrame = -1;
        int _heldFrames;
        bool _manualAuthorizedThisMode;
        Vector2 _demoPanelScroll;
        string _status = "loading lab scene";

        static float[] OpenControls()
        {
            var values = new float[20];
            for (int i = 3; i < 20; i += 4)
                values[i] = 0.5f; // spread channels rest at 0.5 in the frozen rig contract
            return values;
        }

        IEnumerator Start()
        {
            InitializeWristMappers();
            if (FindObjectOfType<PhysicalGraspLabDriver>(true) == null)
            {
                var load = SceneManager.LoadSceneAsync(LabScenePath, LoadSceneMode.Additive);
                if (load == null)
                {
                    _status = "lab scene load failed: " + LabScenePath;
                    yield break;
                }

                while (!load.isDone)
                    yield return null;
            }
            CacheChain();
            LabReady = _host != null && _physicalLab != null && _executor != null;
            if (!LabReady)
            {
                _status = "production chain missing (single Host/Router/Executor required)";
                Debug.LogWarning("[NeuralifeDemo] " + _status +
                                 " host=" + (_host != null) +
                                 " lab=" + (_physicalLab != null) +
                                 " executor=" + (_executor != null) +
                                 " loadedScenes=" + SceneManager.sceneCount);
                yield break;
            }
            ApplyDemoPresentation();
            EnterMode(_startMode);
        }

        void OnDisable()
        {
            // A disabled/destroyed producer must not leave an authorized
            // MANUAL lane active in the Router after its frame stream stops.
            if (_grant != null && _host != null)
                _host.RevokeAuthorizedInput(_grant);
            _grant = null;
            _manualAuthorizedThisMode = false;
            _status = "Manual producer disabled; re-enter Joint Control for a fresh grant";
        }

        void InitializeWristMappers()
        {
            InitializeWristMapper(0, _leftWristCalibration, WristSide.Left);
            InitializeWristMapper(1, _rightWristCalibration, WristSide.Right);
        }

        void InitializeWristMapper(int slot, AnatomicalWristCalibration calibration,
                                   WristSide expectedSide)
        {
            _wristMappers[slot] = null;
            _wristMapperErrors[slot] = null;
            if (calibration.Side != expectedSide)
            {
                _wristMapperErrors[slot] = "calibration side does not match this hand";
                return;
            }
            if (!AnatomicalWristMotionMapper.ValidateCalibration(calibration))
            {
                _wristMapperErrors[slot] =
                    "invalid calibration: require finite neutral and orthogonal unit axes";
                return;
            }
            _wristMappers[slot] = new AnatomicalWristMotionMapper(
                calibration, AnatomicalWristMotionMapper.ProvenanceSoftwareReference);
        }

        /// <summary>
        /// One-time demo-entry cleanup: silence legacy lab HUDs, hide
        /// world-space diagnostic text and display-only debug markers, and
        /// retire the additive lab camera so exactly one camera renders.
        /// Never destroys anything; lab scenes opened standalone keep their
        /// full diagnostics because this only runs from the DemoHub.
        /// </summary>
        void ApplyDemoPresentation()
        {
            if (_physicalLab != null)
                _physicalLab.showOnGui = false;
            if (_stage2 != null)
                HideStatusText(_stage2);
            HideStatusText(_physicalLab);
            var contactDriver = FindObjectOfType<ContactGraspLabDriver>(true);
            if (contactDriver != null)
                contactDriver.statusText.gameObject.SetActive(false);

            foreach (var name in new[] {
                "ContactGraspStatus", "PhysicalGraspStatus",   // giant center texts
                "FiveFingerContactVisualization",              // contact-normal lines
                "PhysicalPlacementGoals" })                    // placement-goal ghosts
            {
                // NB: ReusableContactTargets (the parents of the three live
                // PhysicalGraspBody instances) must stay active — deactivating
                // it detaches the colliders from physics (attachedRigidbody
                // resolves null on an inactive hierarchy) and fails lab reset.
                var go = GameObject.Find(name);
                if (go != null) go.SetActive(false);
            }

            var keep = Camera.main;
            if (keep == null) return;
            foreach (var cam in FindObjectsByType<Camera>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (cam != keep)
                    cam.enabled = false;
            }
        }

        static void HideStatusText(MonoBehaviour driver)
        {
            if (driver == null) return;
            var field = driver.GetType().GetField("statusText");
            if (field?.GetValue(driver) is TextMesh text)
                text.gameObject.SetActive(false);
        }

        /// <summary>Locate the already-authored production chain; never instantiate a second one.</summary>
        public bool CacheChain()
        {
            _host = FindObjectOfType<VirtualHandHost>(true);
            _controllerPair = FindObjectOfType<ControllerHandPair>(true);
            _physicalLab = FindObjectOfType<PhysicalGraspLabDriver>(true);
            _executor = FindObjectOfType<PhysicalGraspExecutor>(true);
            if (_host == null || _physicalLab == null || _executor == null)
                return false;
            _stage2 = FindObjectOfType<InHandManipulationLabDriver>(true);
            return true;
        }

        /// <summary>
        /// Frame the hub camera on the hands after the rig renders: close-up
        /// for JointControl/keyboard, wider for the replay environments.
        /// Camera-only: hand transforms are never touched by the demo layer.
        /// </summary>
        void FrameCameraOnHands(bool closeUp)
        {
            var cam = Camera.main;
            if (cam == null) return;
            var bounds = new Bounds(Vector3.zero, Vector3.zero);
            bool has = false;
            foreach (var rig in FindObjectsByType<HandRigDriver>(FindObjectsSortMode.None))
                foreach (var renderer in rig.GetComponentsInChildren<Renderer>(true))
                {
                    if (!has) { bounds = renderer.bounds; has = true; }
                    else bounds.Encapsulate(renderer.bounds);
                }
            if (!has) return;
            Vector3 center = bounds.center;
            float vHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float hHalf = vHalf * cam.aspect;
            float distance = Mathf.Max(bounds.extents.y / vHalf,
                                       bounds.extents.x / hHalf) * 1.2f + 0.3f;
            if (closeUp) distance *= 0.9f;
            cam.transform.position = center + new Vector3(0f, 0.05f, -distance);
            cam.transform.LookAt(center);
        }

        /// <summary>
        /// Switch mode. Clears previous grants, stops running replay, releases
        /// physics bindings/pending targets and resets both lab drivers before
        /// entering the new mode.
        /// </summary>
        public bool EnterMode(DemoMode mode)
        {
            if (!LabReady && !CacheChain())
                return false;
            ClearModeState();
            // Mode-level input exclusivity (R20 output-ownership decision, A).
            // Ownership is claimed BEFORE the mode is entered, so a mode can
            // never run in a half-owned state where an authorized software
            // lane and a replay source both have a claim on the same rig.
            if (mode == DemoMode.JointControl && !ClaimTrackedRouteForManual())
                return false;
            if ((mode == DemoMode.PhysicalGraspReplay ||
                 mode == DemoMode.InHandManipulationReplay) &&
                !ClaimTrackedRouteForReplay())
                return false;
            CurrentMode = mode;
            switch (mode)
            {
                case DemoMode.JointControl:
                    _physicalLab.externalExperimentControl = true;   // manual mode does not auto-physics
                    _physicalLab.autoRun = false;
                    if (AuthorizeManual())
                        _status = "Joint Control · authorized MANUAL (both hands, 20 channels)" +
                                  " · lab replay source detached";
                    else
                        _status = "Joint Control · authorization refused";
                    break;

                case DemoMode.PhysicalGraspReplay:
                    _physicalLab.externalExperimentControl = false;
                    _physicalLab.autoRun = true;
                    _physicalLab.Initialize();
                    _physicalLab.SelectScenario(0);
                    _physicalLab.StartAutoDemo();
                    _status = "Physical Grasp Replay · REPLAY / UNITY physics";
                    break;

                case DemoMode.InHandManipulationReplay:
                    if (_stage2 == null)
                    {
                        // Add the production Stage2 driver to the SAME lab object:
                        // it reuses the single router / contact state machine / executor.
                        _stage2 = _physicalLab.gameObject.AddComponent<InHandManipulationLabDriver>();
                    }
                    _stage2.Initialize();
                    _stage2.autoRun = true;
                    _stage2.SelectScenario(0);
                    _stage2.StartAutoDemo();
                    _status = "In-Hand Manipulation Replay · REPLAY / UNITY physics";
                    break;

                case DemoMode.KeyboardPrototype:
                    EnsureKeyboard();
                    _status = "Keyboard Prototype · software/manual input";
                    break;
            }
            FrameCameraOnHands(mode != DemoMode.PhysicalGraspReplay &&
                               mode != DemoMode.InHandManipulationReplay);
            return true;
        }

        void ClearModeState()
        {
            if (_grant != null && _host != null)
                _host.RevokeAuthorizedInput(_grant);
            _grant = null;
            _manualAuthorizedThisMode = false;
            _status = string.Empty;
            // A new mode starts from the open pose with no wrist, otherwise the
            // previous mode's held pose would stream into the next one.
            // GLM-H06-110: per-side wrist state, both sides cleared.
            _wristSetPerSide[0] = false;
            _wristSetPerSide[1] = false;
            // r5: the drafts are operator intent — give them the same clean
            // slate so the sliders do not replay the previous mode's values
            // into the next mode's Apply.
            _draftWristPositions[0] = Vector3.zero;
            _draftWristPositions[1] = Vector3.zero;
            _draftWristChannels[0] = default;
            _draftWristChannels[1] = default;
            Array.Copy(OpenControls(), _leftControls, 20);
            Array.Copy(OpenControls(), _rightControls, 20);

            if (_physicalLab != null)
            {
                _physicalLab.StopAutoDemo();
                _physicalLab.ResetLab();
            }
            if (_stage2 != null)
            {
                _stage2.StopAutoDemo();
                _stage2.ResetLab();
            }
            if (_executor != null)
                _executor.ReleaseAll();       // no stale target survives a mode switch
            if (_keyboardRoot != null)
                _keyboardRoot.SetActive(CurrentMode == DemoMode.KeyboardPrototype);
            _keyboardStep = 0;
        }

        /// <summary>
        /// A software MANUAL lane may only be granted once this lab's own replay
        /// source is detached from the Host and the Host provably holds no
        /// tracked source. Detaching is scoped to the source this lab created:
        /// a route owned by anything else — notably a trusted device — makes the
        /// claim fail instead of being cleared, because a presentation mode must
        /// never seize a live device route.
        /// </summary>
        bool ClaimTrackedRouteForManual()
        {
            if (_physicalLab == null || _host == null)
                return false;
            if (!_physicalLab.DeactivateOwnedReplaySource())
            {
                _status = "Joint Control refused: tracked route is not owned by this lab" +
                          " (a device or foreign source must be released first)";
                return false;
            }
            if (_host.AttachedTrackedSource != null)
            {
                _status = "Joint Control refused: a tracked source is still attached";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Replay modes must own the tracked route they drive. Claiming it here
        /// makes ownership explicit instead of relying on the lab's internal
        /// reset order; the scenario reset that follows re-primes the source.
        /// </summary>
        bool ClaimTrackedRouteForReplay()
        {
            if (_physicalLab == null)
                return false;
            if (!_physicalLab.ActivateOwnedReplaySource())
            {
                _status = "replay refused: tracked route is owned by another source";
                return false;
            }
            return true;
        }

        bool AuthorizeManual()
        {
            long highestEpoch = Math.Max(0L, _epoch);
            foreach (SeatedHandSide side in new[]
                     { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                if (!_host.TryGetAuthorizedInputSnapshot(side, out var snapshot) ||
                    snapshot.Lanes == null)
                    continue;
                foreach (var lane in snapshot.Lanes)
                    if (lane.Source == AuthorizedHandInputSource.Manual &&
                        lane.Epoch > highestEpoch)
                        highestEpoch = lane.Epoch;
            }
            if (highestEpoch == long.MaxValue)
            {
                _status = "authorization refused: MANUAL epoch space exhausted";
                return false;
            }
            _epoch = highestEpoch + 1;
            _revision = 0;
            if (_host.TryAuthorizeSoftwareInput(AuthorizedHandInputSource.Manual,
                    ManualSourceId, out var grant, out var decision))
            {
                _grant = grant;
                _manualAuthorizedThisMode = true;
                return true;
            }
            _status = "authorization refused: " + decision.Refusal + " " + decision.Detail;
            return false;
        }

        /// <summary>
        /// Submit one frame through the single authorized ingress. Caller
        /// supplies the full 20-channel vector; the router/composer own the
        /// only rig write.
        /// </summary>
        public bool SubmitManual(DemoHand hand, float[] controls20)
        {
            if (CurrentMode != DemoMode.JointControl || _grant == null || controls20 == null ||
                controls20.Length != 20)
                return false;
            var side = hand == DemoHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
            int wristSlot = hand == DemoHand.Left ? 0 : 1;
            var controls = (float[])controls20.Clone();
            _revision++;
            double timestampS = StampFor(wristSlot);
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, timestampS, controls,
                hasWrist: _wristSetPerSide[wristSlot],
                wristPositionM: _wristPositions[wristSlot],
                wristRotationXyzw: _wristRotations[wristSlot]);
            // r5: same commit-after-accept discipline as SubmitWrist — the
            // finger and wrist caches feed this full side frame, so a refused
            // manual submit must not leave unauthorized state cached either.
            // Including the last accepted wrist here prevents a finger-only
            // UI update from clearing that side's wrist until the held stream
            // gets its next turn.
            bool accepted = _host.TrySubmitAuthorizedInput(_grant, in frame, out var decision)
                && decision.Accepted;
            if (!accepted)
            {
                _revision--;
                return false;
            }
            _lastSubmitFrame = Time.frameCount;
            _lastManualTimestampS[wristSlot] = timestampS;
            if (hand == DemoHand.Left) Array.Copy(controls, _leftControls, 20);
            else Array.Copy(controls, _rightControls, 20);
            return true;
        }

        /// <summary>
        /// Wrist pose for the same authorized lane (metres, whole quaternion).
        /// GLM-H06-110: side-specific — a left wrist submit no longer
        /// overwrites the right hand's target.
        /// r4 (codex-review-20261204-ready-wave): commit-after-accept — the
        /// controller's cached wrist state is written ONLY after the host
        /// accepts the frame, so a refused submit (invalid quaternion,
        /// non-finite values, stale stamp) leaves the previously accepted
        /// both-side wrist poses and all 20 finger channels untouched and
        /// cannot poison the next frame.
        /// </summary>
        public bool SubmitWrist(DemoHand hand, Vector3 positionM, Quaternion rotation)
        {
            if (CurrentMode != DemoMode.JointControl || _grant == null)
                return false;
            int slot = hand == DemoHand.Left ? 0 : 1;
            var side = hand == DemoHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
            // A wrist update must not touch the joint pose: the operator is
            // moving the hand, not resetting the fingers to open.
            var controls = (float[])(hand == DemoHand.Left ? _leftControls : _rightControls).Clone();
            _revision++;
            double timestampS = StampFor(slot);
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, timestampS, controls,
                hasWrist: true, wristPositionM: positionM, wristRotationXyzw: rotation);
            bool accepted = _host.TrySubmitAuthorizedInput(_grant, in frame, out var decision)
                && decision.Accepted;
            if (!accepted)
            {
                // Refused: roll the revision back so the next accepted submit
                // stays contiguous, and change nothing else.
                _revision--;
                return false;
            }
            _lastSubmitFrame = Time.frameCount;
            _lastManualTimestampS[slot] = timestampS;
            _wristPositions[slot] = positionM;
            _wristRotations[slot] = rotation;
            _wristSetPerSide[slot] = true;
            return true;
        }

        /// <summary>
        /// Composes the per-side H06-111 channels in the explicit software
        /// reference frame used by this hand-only rig. The current prefab has
        /// no forearm bone, so this is not a measured anatomical calibration;
        /// the software forearm frame is assumed aligned with tracking-origin
        /// local coordinates.
        /// </summary>
        public bool TryComposeAnatomicalWristRotation(
            DemoHand hand, AnatomicalWristPose channels,
            out Quaternion rotation, out AnatomicalWristPose reconstructed,
            out string refusal)
        {
            rotation = Quaternion.identity;
            reconstructed = default;
            refusal = null;
            int slot = hand == DemoHand.Left ? 0 : hand == DemoHand.Right ? 1 : -1;
            if (slot < 0)
            {
                refusal = "hand must be Left or Right";
                return false;
            }
            var mapper = _wristMappers[slot];
            if (mapper == null)
            {
                refusal = _wristMapperErrors[slot] ?? "wrist mapper is not initialized";
                return false;
            }
            try
            {
                rotation = mapper.ComposeCommand(channels);
                reconstructed = mapper.DecomposePose(rotation);
                if (!reconstructed.IsWithinRom(AnatomicalWristMotionMapper.RomLimitRad))
                {
                    rotation = Quaternion.identity;
                    refusal = "reconstructed pose exceeded the software bound or residual tolerance";
                    return false;
                }
                return true;
            }
            catch (ArgumentException exception)
            {
                rotation = Quaternion.identity;
                refusal = exception.Message;
                return false;
            }
        }

        /// <summary>Maps PS/FE/RU and submits through the existing authorized wrist ingress.</summary>
        public bool SubmitAnatomicalWrist(
            DemoHand hand, Vector3 positionM, AnatomicalWristPose channels,
            out AnatomicalWristPose reconstructed, out string refusal)
        {
            if (!TryComposeAnatomicalWristRotation(hand, channels, out var rotation,
                    out reconstructed, out refusal))
                return false;
            if (SubmitWrist(hand, positionM, rotation))
                return true;
            refusal = "authorized Host/Router wrist submit was refused";
            return false;
        }

        public string WristCalibrationProvenance(DemoHand hand)
        {
            int slot = hand == DemoHand.Left ? 0 : hand == DemoHand.Right ? 1 : -1;
            if (slot < 0)
                return "invalid hand";
            return _wristMappers[slot]?.Provenance ??
                   (_wristMapperErrors[slot] ?? "uninitialized");
        }

        public AnatomicalWristCalibration WristCalibration(DemoHand hand) =>
            hand == DemoHand.Left ? _leftWristCalibration : _rightWristCalibration;

        public bool TryGetDisplayedWristPose(DemoHand hand, out Pose trackingLocalPose,
                                             out ControllerHandPair.PoseSource source)
        {
            trackingLocalPose = default;
            source = ControllerHandPair.PoseSource.Hidden;
            if (_controllerPair == null)
                return false;
            var wrist = hand == DemoHand.Left ? _controllerPair.leftWrist :
                        hand == DemoHand.Right ? _controllerPair.rightWrist : null;
            if (wrist == null || wrist.trackingSpace == null)
                return false;
            source = hand == DemoHand.Left ? _controllerPair.LeftSource : _controllerPair.RightSource;
            trackingLocalPose = new Pose(
                wrist.trackingSpace.InverseTransformPoint(wrist.transform.position),
                Quaternion.Inverse(wrist.trackingSpace.rotation) * wrist.transform.rotation);
            return true;
        }

        /// <summary>Diagnostics only: how many frames the held pose streamed.</summary>
        public int HeldFrames => _heldFrames;
        public long LaneEpoch => _epoch;

        public float[] Controls(DemoHand hand) =>
            (float[])(hand == DemoHand.Left ? _leftControls : _rightControls).Clone();

        /// <summary>
        /// An authorized software lane is an input SOURCE, not a one-shot
        /// command: the router drops a lane whose last frame goes stale, so a
        /// slider the operator released would snap back to the open pose. Keep
        /// streaming the current pose while the lane is held, exactly like a
        /// device streaming at frame rate. Still the same single ingress.
        /// </summary>
        void Update()
        {
            if (CurrentMode != DemoMode.JointControl || _host == null)
                return;
            if (_grant == null)
                return;   // EnterMode owns re-authorization; no per-frame retry.
            // One frame per tick. An explicit SubmitManual/SubmitWrist already
            // spoke for this frame; adding a second frame with the same
            // timestamp would be refused as non-monotonic.
            if (_lastSubmitFrame == Time.frameCount)
                return;
            _lastSubmitFrame = Time.frameCount;
            _heldFrames++;
            StreamHeldPose(SeatedHandSide.Left, _leftControls);
            StreamHeldPose(SeatedHandSide.Right, _rightControls);
        }

        // Two submissions can observe the same clock value in one Unity tick,
        // and each side's lane demands strictly increasing timestamps. Use the
        // high-resolution monotonic clock; StampFor adds a tie-break only for
        // an actual same-side clock collision.
        double StampFor(int sideSlot)
        {
            double nowS = Time.realtimeSinceStartupAsDouble;
            if (double.IsNaN(nowS) || double.IsInfinity(nowS))
                return nowS;
            double previousS = _lastManualTimestampS[sideSlot];
            return nowS > previousS ? nowS : previousS + TimestampTieBreakSeconds;
        }

        void StreamHeldPose(SeatedHandSide side, float[] controls)
        {
            _revision++;
            // GLM-H06-110: the held stream now carries the SIDE-SPECIFIC
            // wrist (finger frames no longer omit wrist state when one was
            // submitted for that side).
            int slot = side == SeatedHandSide.Left ? 0 : 1;
            double timestampS = StampFor(slot);
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, timestampS,
                (float[])controls.Clone(), hasWrist: _wristSetPerSide[slot],
                wristPositionM: _wristPositions[slot],
                wristRotationXyzw: _wristRotations[slot]);
            bool accepted = _host.TrySubmitAuthorizedInput(_grant, in frame, out var decision)
                && decision.Accepted;
            if (accepted)
            {
                _lastManualTimestampS[slot] = timestampS;
                return;
            }
            // A capability that was revoked or refused outright is spent; stop
            // streaming it. A lane preempted by a tracked source recovers on
            // its own once that source stops publishing, so it is left alone:
            // bumping the epoch here would spin every frame while the preempting
            // source is live.
            if (decision.Refusal == AuthorizedHandInputRefusal.GrantRevoked ||
                decision.Refusal == AuthorizedHandInputRefusal.Unauthorized ||
                decision.Refusal == AuthorizedHandInputRefusal.HostDisabled)
                _grant = null;
        }

        public bool TryGetSnapshot(SeatedHandSide side, out AuthorizedHandInputSnapshot snapshot)
        {
            snapshot = default;
            return _host != null && _host.TryGetAuthorizedInputSnapshot(side, out snapshot);
        }

        public bool EnterReplayScenario(int index)
        {
            if (CurrentMode == DemoMode.PhysicalGraspReplay && _physicalLab != null)
            {
                _physicalLab.SelectScenario(index);
                return true;
            }
            if (CurrentMode == DemoMode.InHandManipulationReplay && _stage2 != null)
            {
                _stage2.SelectScenario(index);
                return true;
            }
            return false;
        }

        // --------------------------------------------------- keyboard mode ---

        void EnsureKeyboard()
        {
            if (_keyboardRoot == null)
            {
                _keyboardRoot = new GameObject("R20_KeyboardPrototype");
                var board = new GameObject("Board");
                board.transform.SetParent(_keyboardRoot.transform, false);
                board.transform.localPosition = new Vector3(0f, 1.1f, 1.2f);
                board.transform.localScale = Vector3.one;
                if (Camera.main != null)
                    board.transform.LookAt(Camera.main.transform.position);
                board.AddComponent<KeyboardBoardMeshBuilder>();
                _ingress = board.AddComponent<KeyboardContactIngress>();
                _ingress.board = board.transform;
                var driver = new GameObject("SoftwareProbeDriver");
                driver.transform.SetParent(_keyboardRoot.transform, false);
                _keyboardDriver = driver.AddComponent<KeyboardLabSceneDriver>();
                _keyboardDriver.board = board.transform;
                _keyboardDriver.ingress = _ingress;
            }
            _keyboardRoot.SetActive(true);
            _ingress.ResetSession();
            _keyboardDriver.ResetSession();
            var plan = new KeyboardLabSceneDriver.ProbeStep["NEURALIFE".Length];
            for (int i = 0; i < plan.Length; i++)
            {
                plan[i] = new KeyboardLabSceneDriver.ProbeStep
                {
                    Key = "NEURALIFE"[i],
                    Finger = KeyboardLab.FingerFor("NEURALIFE"[i]),
                };
            }
            _keyboardDriver.plan = plan;
        }

        /// <summary>One positioned, episode-identified probe through the keyboard ingress.</summary>
        public bool StepKeyboard()
        {
            if (CurrentMode != DemoMode.KeyboardPrototype || _keyboardDriver == null)
                return false;
            bool ok = _keyboardDriver.ExecuteNextStep();
            if (ok) _keyboardStep++;
            return ok;
        }

        public int KeyboardStepsExecuted => _keyboardStep;

        // --------------------------------------------------------- UI panel ---

        void OnGUI()
        {
            GUI.skin = GUI.skin ?? GUI.skin;
            GUILayout.BeginArea(new Rect(8f, 8f, 430f, Screen.height - 16f));
            _demoPanelScroll = GUILayout.BeginScrollView(_demoPanelScroll);
            GUILayout.BeginVertical("box");
            GUILayout.Label("Neuralife R20 · Unified Technical Demo", GUI.skin.box);
            GUILayout.Label("Mode: " + CurrentMode + (LabReady ? "" : " [lab not loaded]"));
            GUILayout.Label("Input lane: " + LaneForMode());
            GUILayout.Label(_status);

            GUILayout.BeginHorizontal();
            foreach (DemoMode mode in Enum.GetValues(typeof(DemoMode)))
                if (GUILayout.Button(mode.ToString()))
                    EnterMode(mode);
            GUILayout.EndHorizontal();

            if (CurrentMode == DemoMode.JointControl)
                DrawJointPanel();
            else if (CurrentMode == DemoMode.PhysicalGraspReplay ||
                     CurrentMode == DemoMode.InHandManipulationReplay)
                DrawReplayPanel();
            else if (CurrentMode == DemoMode.KeyboardPrototype)
                DrawKeyboardPanel();

            DrawStatePanel();
            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void DrawJointPanel()
        {
            GUILayout.Label("MANUAL grant: " + (_grant != null ? "active" : "none") +
                            " · epoch " + _epoch + " · revision " + _revision);
            foreach (DemoHand hand in new[] { DemoHand.Left, DemoHand.Right })
            {
                var controls = Controls(hand);
                GUILayout.Label(hand + " channels (0..19, 0..1):");
                for (int i = 0; i < 20; i++)
                    controls[i] = GUILayout.HorizontalSlider(controls[i], 0f, 1f, GUILayout.Width(300f));
                if (GUILayout.Button("Apply " + hand + " 20 channels"))
                    SubmitManual(hand, controls);

                // GLM-H06-111: the panel edits calibrated PS/FE/RU channels,
                // not Euler angles. These per-side defaults are an explicit
                // software reference because this prefab has no forearm bone.
                // Sliders edit the DRAFT; only an accepted Host submit changes
                // the wrist cache streamed on later frames.
                int slot = hand == DemoHand.Left ? 0 : 1;
                GUILayout.Label(hand + " wrist (m; side-specific" +
                                (_wristSetPerSide[slot] ? ", set)" : ", unset)"));
                _draftWristPositions[slot] = new Vector3(
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].x, -0.2f, 0.2f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].y, -0.2f, 0.2f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].z, -0.2f, 0.2f, GUILayout.Width(200f)));

                var calibration = hand == DemoHand.Left
                    ? _leftWristCalibration : _rightWristCalibration;
                GUILayout.Label("Calibration: " + WristCalibrationProvenance(hand) +
                    " · forearm frame assumed aligned with tracking origin; not clinical data");
                GUILayout.Label("PS axis " + calibration.TwistAxis +
                    " · FE axis " + calibration.FlexionAxis +
                    " · RU axis Cross(PS,FE)");
                GUILayout.Label("Neutral local rotation: " + calibration.NeutralLocal);
                float softwareLimitDegrees =
                    (float)(AnatomicalWristMotionMapper.RomLimitRad * Mathf.Rad2Deg);
                var draft = _draftWristChannels[slot];
                GUILayout.Label("PS (deg; configured twist axis): " +
                    (draft.PronationSupinationRad * Mathf.Rad2Deg).ToString("F1"));
                draft.PronationSupinationRad = GUILayout.HorizontalSlider(
                    (float)(draft.PronationSupinationRad * Mathf.Rad2Deg),
                    -softwareLimitDegrees, softwareLimitDegrees, GUILayout.Width(300f)) * Mathf.Deg2Rad;
                GUILayout.Label("FE (deg): " +
                    (draft.FlexionExtensionRad * Mathf.Rad2Deg).ToString("F1"));
                draft.FlexionExtensionRad = GUILayout.HorizontalSlider(
                    (float)(draft.FlexionExtensionRad * Mathf.Rad2Deg),
                    -softwareLimitDegrees, softwareLimitDegrees, GUILayout.Width(300f)) * Mathf.Deg2Rad;
                GUILayout.Label("RU (deg): " +
                    (draft.RadialUlnarRad * Mathf.Rad2Deg).ToString("F1"));
                draft.RadialUlnarRad = GUILayout.HorizontalSlider(
                    (float)(draft.RadialUlnarRad * Mathf.Rad2Deg),
                    -softwareLimitDegrees, softwareLimitDegrees, GUILayout.Width(300f)) * Mathf.Deg2Rad;
                draft.ResidualRad = 0.0;
                _draftWristChannels[slot] = draft;

                bool draftValid = TryComposeAnatomicalWristRotation(hand, draft,
                    out _, out var reconstructed, out var mappingRefusal);
                if (draftValid)
                {
                    GUILayout.Label("Reconstructed PS/FE/RU (deg): " +
                        (reconstructed.PronationSupinationRad * Mathf.Rad2Deg).ToString("F1") + " / " +
                        (reconstructed.FlexionExtensionRad * Mathf.Rad2Deg).ToString("F1") + " / " +
                        (reconstructed.RadialUlnarRad * Mathf.Rad2Deg).ToString("F1") +
                        " · residual " + (reconstructed.ResidualRad * Mathf.Rad2Deg).ToString("F4") + " deg");
                    GUILayout.Label("Software channel bound: ±" + softwareLimitDegrees.ToString("F0") +
                        " deg per channel; not a clinical ROM limit.");
                    if (GUILayout.Button("Apply " + hand + " PS/FE/RU wrist pose"))
                    {
                        if (!SubmitAnatomicalWrist(hand, _draftWristPositions[slot], draft,
                                out _, out var refusal))
                            _status = "wrist refused: " + refusal;
                    }
                }
                else
                {
                    GUILayout.Label("Anatomical mapping disabled: " + mappingRefusal);
                }
                if (_wristSetPerSide[slot] && _wristMappers[slot] != null)
                {
                    try
                    {
                        var accepted = _wristMappers[slot].DecomposePose(_wristRotations[slot]);
                        GUILayout.Label("Accepted cache PS/FE/RU (deg): " +
                            (accepted.PronationSupinationRad * Mathf.Rad2Deg).ToString("F1") + " / " +
                            (accepted.FlexionExtensionRad * Mathf.Rad2Deg).ToString("F1") + " / " +
                            (accepted.RadialUlnarRad * Mathf.Rad2Deg).ToString("F1") +
                            " · residual " + (accepted.ResidualRad * Mathf.Rad2Deg).ToString("F4") + " deg");
                    }
                    catch (ArgumentException exception)
                    {
                        GUILayout.Label("Accepted cache is outside the software mapping bound: " +
                                        exception.Message);
                    }
                }
                if (TryGetDisplayedWristPose(hand, out var applied, out var poseSource))
                    GUILayout.Label("Displayed wrist Transform: " + poseSource +
                        " · tracking-local p=" + applied.position + " q=" + applied.rotation);
                else
                    GUILayout.Label("Displayed wrist Transform: unavailable");
                if (GUILayout.Button("Reset " + hand + " wrist to neutral"))
                {
                    // Zero anatomical channels compose the configured neutral.
                    // SubmitWrist re-uses the current finger state and still
                    // commits only if the Host accepts the frame.
                    _draftWristPositions[slot] = Vector3.zero;
                    _draftWristChannels[slot] = default;
                    if (!SubmitAnatomicalWrist(hand, Vector3.zero, default,
                            out _, out var refusal))
                        _status = "wrist neutral refused: " + refusal;
                }
            }
            if (GUILayout.Button("Natural / open pose"))
            {
                SubmitManual(DemoHand.Left, OpenControls());
                SubmitManual(DemoHand.Right, OpenControls());
            }
            if (GUILayout.Button("Save pose (memory)"))
                SavePose();
            if (_savedPose && GUILayout.Button("Restore saved pose"))
                RestorePose();
        }

        bool _savedPose;
        float[] _savedLeft;
        float[] _savedRight;
        // GLM-H06-110: save/restore now covers the side-specific wrist too
        // (previously fingers-only, so a restored pose lost the wrist).
        Vector3[] _savedWristPositions = new Vector3[2];
        Quaternion[] _savedWristRotations = new Quaternion[2];
        bool[] _savedWristSetPerSide = new bool[2];

        void DrawReplayPanel()
        {
            if (GUILayout.Button("Next scenario"))
                EnterReplayScenario((CurrentMode == DemoMode.PhysicalGraspReplay
                    ? (int)_physicalLab.SelectedScenario
                    : (int)_stage2.SelectedScenario) + 1);
            if (CurrentMode == DemoMode.PhysicalGraspReplay)
                GUILayout.Label("Selected: " + _physicalLab.SelectedScenario);
            else if (_stage2 != null)
                GUILayout.Label("Selected: " + _stage2.SelectedScenario);
            if (GUILayout.Button("Restart replay"))
            {
                if (CurrentMode == DemoMode.PhysicalGraspReplay) _physicalLab.StartAutoDemo();
                else if (_stage2 != null) _stage2.StartAutoDemo();
            }
        }

        void DrawKeyboardPanel()
        {
            GUILayout.Label("Keyboard Prototype · software/manual input");
            GUILayout.Label("Text: " + KeyboardText);
            if (GUILayout.Button("Type next letter (NEURALIFE)"))
                StepKeyboard();
            GUILayout.Label("Probe steps: " + KeyboardStepsExecuted);
        }

        void DrawStatePanel()
        {
            GUILayout.Label("--- state ---");
            TryGetSnapshot(SeatedHandSide.Left, out var left);
            TryGetSnapshot(SeatedHandSide.Right, out var right);
            GUILayout.Label("L: " + LaneText(left) + "   R: " + LaneText(right));
            int ownerId = -1;
            FingerContactHand ownerHand = FingerContactHand.Left;
            if (_host != null)
                for (int id = 0; id < 8; id++)
                    if (_host.GraspCoordinator.TryGetOwner(id, out ownerHand))
                    {
                        ownerId = id;
                        break;
                    }
            GUILayout.Label("Object owner: " + (ownerId < 0 ? "none" : ownerHand + " / object " + ownerId));
            GUILayout.Label("Binding generation: " + (_executor != null ? _executor.ActiveBindingCount : 0));
            GUILayout.Label("Physics step: " + (_executor != null ? _executor.LastPhysicsStepSequence : 0));
            GUILayout.Label("Pending target: " + (_executor != null && _executor.HasPendingRelativeTarget));
            GUILayout.Label("Target commits: " + (_executor != null ? _executor.LastAcceptedCommandSequence : 0));
            GUILayout.Label("Joints: hand 40 / physics " +
                            UnityEngine.Object.FindObjectsByType<ConfigurableJoint>(FindObjectsSortMode.None).Length);
            GUILayout.Label("Keyboard text: " + KeyboardText);
        }

        string LaneForMode()
        {
            switch (CurrentMode)
            {
                case DemoMode.JointControl: return "MANUAL (authorized software)";
                case DemoMode.KeyboardPrototype: return "MANUAL / software probe (keyboard)";
                default: return "REPLAY (software) + UNITY_SIMULATION physics";
            }
        }

        static string LaneText(AuthorizedHandInputSnapshot s) =>
            s.Active ? s.Source + " ep=" + s.Epoch + " rev=" + s.Revision + " refusals=" + s.LastRefusal
                     : "inactive";

        // -------------------------------------------------- save/restore UI ---

        public bool SavePose()
        {
            _savedLeft = Controls(DemoHand.Left);
            _savedRight = Controls(DemoHand.Right);
            // GLM-H06-110: include the side-specific wrist in the snapshot.
            for (int slot = 0; slot < 2; slot++)
            {
                _savedWristPositions[slot] = _wristPositions[slot];
                _savedWristRotations[slot] = _wristRotations[slot];
                _savedWristSetPerSide[slot] = _wristSetPerSide[slot];
            }
            _savedPose = true;
            return true;
        }

        public bool RestorePose()
        {
            if (!_savedPose || _savedLeft == null || _savedRight == null)
                return false;
            // r5 (hour15-recheck): no cache prewrites — every per-side
            // submit changes the accepted caches only when it succeeds
            // (inside SubmitManual / SubmitWrist / RestoreWristFor).
            bool fingers = SubmitManual(DemoHand.Left, _savedLeft) &
                           SubmitManual(DemoHand.Right, _savedRight);
            bool leftOk = RestoreWristFor(DemoHand.Left);
            bool rightOk = RestoreWristFor(DemoHand.Right);
            return fingers && leftOk && rightOk;
        }

        /// <summary>
        /// Restores one side's wrist semantics exactly: a side whose snapshot
        /// had no wrist submits an explicit no-wrist finger frame so any
        /// earlier wrist target in the authorized path is cleared, instead of
        /// silently keeping a stale pose.
        /// </summary>
        bool RestoreWristFor(DemoHand hand)
        {
            int slot = hand == DemoHand.Left ? 0 : 1;
            if (_savedWristSetPerSide[slot])
                return SubmitWrist(hand, _savedWristPositions[slot],
                    _savedWristRotations[slot]);
            // r3 (hour11 review): a side whose snapshot had NO wrist clears
            // the wrist target on the SAME authorized frame that carries the
            // RESTORED finger values - OpenControls() here overwrote the
            // just-restored 20 finger channels with an open pose.
            // r5: on success the controller's own wrist cache is cleared too,
            // so the next held-stream frame cannot resurrect the cleared
            // target; on refusal the cache keeps the last accepted pose.
            bool ok = SubmitManualPreservingFingers(hand);
            if (ok)
            {
                _wristSetPerSide[slot] = false;
                _wristPositions[slot] = Vector3.zero;
                _wristRotations[slot] = Quaternion.identity;
            }
            return ok;
        }

        /// <summary>
        /// r3 (hour11 review): submits the CURRENT restored finger controls
        /// with hasWrist=false, so any earlier wrist target in the
        /// authorized path is cleared without touching the fingers.
        /// </summary>
        bool SubmitManualPreservingFingers(DemoHand hand)
        {
            if (CurrentMode != DemoMode.JointControl || _grant == null)
                return false;
            int slot = hand == DemoHand.Left ? 0 : 1;
            var side = hand == DemoHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
            var controls = (float[])(hand == DemoHand.Left ? _leftControls : _rightControls).Clone();
            _revision++;
            double timestampS = StampFor(slot);
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, timestampS, controls,
                hasWrist: false);
            // r5: commit-after-accept, matching SubmitWrist/SubmitManual.
            bool accepted = _host.TrySubmitAuthorizedInput(_grant, in frame, out var decision)
                && decision.Accepted;
            if (!accepted)
            {
                _revision--;
                return false;
            }
            _lastSubmitFrame = Time.frameCount;
            _lastManualTimestampS[slot] = timestampS;
            return true;
        }
}
}
