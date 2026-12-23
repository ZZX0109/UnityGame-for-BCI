using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand.Control.Synergy;
using Neuralife.VirtualHand.H05;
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
    [DisallowMultipleComponent]
    public sealed class NeuralifeDemoController : MonoBehaviour
    {
        public enum DemoMode
        {
            JointControl = 0,
            PhysicalGraspReplay = 1,
            InHandManipulationReplay = 2,
            KeyboardPrototype = 3,
            SynergyControl = 4,
            IkControl = 5,
        }

        public enum DemoHand { Left = 0, Right = 1 }
        public enum SynergySourceMode { ManualCoefficients = 0, ModelPrediction = 1 }

        const string LabScenePath = "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        const string ManualSourceId = "r20.demo.manual";
        const string DefaultModelSourceId = "r20.demo.external-model";
        const string SynergyBasisResourcePath = "Control/H15SyntheticBasis";
        const string IkRigProfileResourcePath = "Rig/ElenaFF/ElenaNativeRig_R";

        [SerializeField] DemoMode _startMode = DemoMode.JointControl;

        public DemoMode CurrentMode { get; private set; }
        public bool LabReady { get; private set; }
        /// <summary>Current human-readable state, also painted on the on-screen panel.</summary>
        public string Status => _status;
        public string KeyboardText => _ingress != null ? _ingress.Text : string.Empty;
        public AuthorizedHandInputGrant ManualGrant => _grant;
        public SynergySourceMode CurrentSynergySourceMode => _synergySourceMode;
        public string SynergyModelSourceId => _synergyModelSourceId;
        public int SynergyRank => _synergyBasis != null ? _synergyBasis.Rank : 0;
        public bool SynergyBasisIsSynthetic => _synergyBasis != null && _synergyBasis.IsSynthetic;
        public HandSynergyDecodeResult LastSynergyResult(DemoHand hand) =>
            _lastSynergyResults[Slot(hand)];
        public FingertipIkResult LastIkResult(DemoHand hand) => _lastIkResults[Slot(hand)];
        public string LastIkStatus(DemoHand hand) => _lastIkStatus[Slot(hand)];
        public string WristMappingProvenance => AnatomicalWristMotionMapper.ProvenanceSoftwareReference;

        VirtualHandHost _host;
        PhysicalGraspLabDriver _physicalLab;
        InHandManipulationLabDriver _stage2;
        PhysicalGraspExecutor _executor;
        AuthorizedHandInputGrant _grant;
        long _epoch;
        long _revision;
        int _keyboardStep;
        KeyboardContactIngress _ingress;
        KeyboardLabSceneDriver _keyboardDriver;
        GameObject _keyboardRoot;
        TextAsset _synergyBasisAsset;
        HandSynergyBasis _synergyBasis;
        HandSynergyDecoder _synergyDecoder;
        readonly float[][] _synergyCoefficients = { null, null };
        readonly float[][] _draftSynergyCoefficients = { null, null };
        readonly HandSynergyDecodeResult[] _lastSynergyResults = new HandSynergyDecodeResult[2];
        readonly long[] _lastModelSequences = new long[2];
        readonly FingertipIkPoseProvider[] _ikProviders = new FingertipIkPoseProvider[2];
        readonly FingertipIkResult[] _lastIkResults = new FingertipIkResult[2];
        readonly long[] _lastIkSequences = new long[2];
        readonly string[] _lastIkStatus = { "no IK proposal", "no IK proposal" };
        readonly Vector3[][] _draftIkOffsets = { new Vector3[5], new Vector3[5] };
        readonly bool[][] _ikTargetEnabled = { new bool[5], new bool[5] };
        SynergySourceMode _synergySourceMode = SynergySourceMode.ManualCoefficients;
        string _synergyModelSourceId = DefaultModelSourceId;
        bool _ownsIntentSource;

        sealed class HandPoseState
        {
            public float[] Controls;
            public bool HasWrist;
            public Vector3 WristPosition;
            public Quaternion WristRotation;
        }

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
        // r5 (hour15-recheck): the sliders edit a DRAFT, never the accepted
        // cache — StreamHeldPose re-submits the cache every frame, so a
        // slider drag without Apply must not surface in the authorized path.
        // Only SubmitWrist's accept branch writes the cache.
        readonly Vector3[] _draftWristPositions = new Vector3[2];
        readonly Quaternion[] _draftWristRotations =
            { Quaternion.identity, Quaternion.identity };
        readonly AnatomicalWristMotionMapper[] _wristMappers =
        {
            new AnatomicalWristMotionMapper(
                AnatomicalWristCalibration.Neutral(WristSide.Left),
                AnatomicalWristMotionMapper.ProvenanceSoftwareReference),
            new AnatomicalWristMotionMapper(
                AnatomicalWristCalibration.Neutral(WristSide.Right),
                AnatomicalWristMotionMapper.ProvenanceSoftwareReference),
        };
        readonly AnatomicalWristPose[] _draftAnatomicalWrist =
            { new AnatomicalWristPose(), new AnatomicalWristPose() };
        int _lastSubmitFrame = -1;
        int _heldFrames;
        bool _manualAuthorizedThisMode;
        string _status = "loading lab scene";

        static float[] OpenControls()
        {
            var values = new float[20];
            for (int i = 3; i < 20; i += 4)
                values[i] = 0.5f; // spread channels rest at 0.5 in the frozen rig contract
            return values;
        }

        static int Slot(DemoHand hand) => hand == DemoHand.Left ? 0 : 1;

        static SeatedHandSide RouterSide(DemoHand hand) =>
            hand == DemoHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;

        static bool IsHandControlMode(DemoMode mode) =>
            mode == DemoMode.JointControl || mode == DemoMode.SynergyControl ||
            mode == DemoMode.IkControl;

        bool IsInferenceControlMode => CurrentMode == DemoMode.IkControl ||
            (CurrentMode == DemoMode.SynergyControl &&
             _synergySourceMode == SynergySourceMode.ModelPrediction);

        bool IsManualControlMode => CurrentMode == DemoMode.JointControl ||
            (CurrentMode == DemoMode.SynergyControl &&
             _synergySourceMode == SynergySourceMode.ManualCoefficients);

        bool EnsureSynergyDecoder()
        {
            if (_synergyDecoder != null)
                return true;
            _synergyBasisAsset = Resources.Load<TextAsset>(SynergyBasisResourcePath);
            if (_synergyBasisAsset == null)
            {
                _status = "Synergy refused: frozen basis resource is missing";
                return false;
            }
            try
            {
                _synergyBasis = HandSynergyBasis.Load(_synergyBasisAsset);
                _synergyDecoder = new HandSynergyDecoder(_synergyBasis);
                for (int slot = 0; slot < 2; slot++)
                {
                    var hand = slot == 0 ? DemoHand.Left : DemoHand.Right;
                    _synergyCoefficients[slot] = _synergyBasis.Encode(Controls(hand));
                    _draftSynergyCoefficients[slot] =
                        (float[])_synergyCoefficients[slot].Clone();
                }
                return true;
            }
            catch (Exception e)
            {
                _synergyBasis = null;
                _synergyDecoder = null;
                _status = "Synergy refused: frozen basis invalid (" + e.Message + ")";
                return false;
            }
        }

        bool EnsureIkProviders()
        {
            if (_ikProviders[0] != null && _ikProviders[1] != null)
                return true;
            var profile = Resources.Load<ElenaNativeRigProfile>(IkRigProfileResourcePath);
            if (profile == null)
            {
                _status = "IK refused: Elena native rig profile missing from Resources";
                return false;
            }
            HandRigDriver left = null, right = null;
            foreach (var driver in FindObjectsByType<HandRigDriver>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (driver.IsMirrored) left = driver;
                else right = driver;
            }
            if (left == null || right == null)
            {
                _status = "IK refused: production left/right Elena drivers are unavailable";
                return false;
            }
            try
            {
                // Both production hands use the same native Elena hierarchy;
                // the mirrored driver owns handedness at application time.
                _ikProviders[0] = FingertipIkPoseProvider.BuildFromProfile(
                    profile, left.transform, "L", null);
                _ikProviders[1] = FingertipIkPoseProvider.BuildFromProfile(
                    profile, right.transform, "R", null);
                return true;
            }
            catch (Exception e)
            {
                _ikProviders[0] = _ikProviders[1] = null;
                _status = "IK refused: Elena chain/profile mismatch (" + e.Message + ")";
                return false;
            }
        }

        public Vector3 IkTargetBindPosition(DemoHand hand, int digit)
        {
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit));
            if (!EnsureIkProviders())
                throw new InvalidOperationException(_status);
            return _ikProviders[Slot(hand)].TipBindPosition(digit);
        }

        IEnumerator Start()
        {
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
            // Freeze the real Elena chain geometry before any user-controlled
            // pose can alter the rig. The solver still writes only through
            // the Router's single production path.
            EnsureIkProviders();
            EnterMode(_startMode);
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
            if (!Enum.IsDefined(typeof(DemoMode), mode))
                return false;
            if (mode == DemoMode.SynergyControl && !EnsureSynergyDecoder())
                return false;
            if (mode == DemoMode.IkControl && !EnsureIkProviders())
                return false;
            bool preserveHandPose = IsHandControlMode(CurrentMode) &&
                                    IsHandControlMode(mode);
            HandPoseState[] preservedPose = preserveHandPose
                ? CaptureHandPoseState() : null;
            CacheCapturedHandPose(preservedPose);
            // Mode-level input exclusivity (R20 output-ownership decision, A).
            // Ownership is claimed BEFORE the mode is entered, so a mode can
            // never run in a half-owned state where an authorized software
            // lane and a replay source both have a claim on the same rig.
            // Preflight before revoking the current producer so a foreign
            // tracked source refusal leaves the active mode intact.
            bool usesSoftwareHandRoute = mode == DemoMode.JointControl ||
                (mode == DemoMode.SynergyControl &&
                 _synergySourceMode == SynergySourceMode.ManualCoefficients);
            bool usesInferenceHandRoute = mode == DemoMode.IkControl ||
                (mode == DemoMode.SynergyControl &&
                 _synergySourceMode == SynergySourceMode.ModelPrediction);
            if ((usesSoftwareHandRoute || usesInferenceHandRoute) &&
                !ClaimTrackedRouteForManual())
                return false;
            if ((mode == DemoMode.PhysicalGraspReplay ||
                 mode == DemoMode.InHandManipulationReplay) &&
                !ClaimTrackedRouteForReplay())
                return false;
            ClearModeState(clearHandPose: !preserveHandPose);
            CurrentMode = mode;
            switch (mode)
            {
                case DemoMode.JointControl:
                    _physicalLab.externalExperimentControl = true;   // manual mode does not auto-physics
                    _physicalLab.autoRun = false;
                    if (AuthorizeManual())
                    {
                        bool restored = RestoreHandPoseState(preservedPose);
                        _status = restored
                            ? "Joint Control · authorized MANUAL (bilateral fingers + wrist)"
                            : "Joint Control · pose restore refused; previous accepted state retained";
                    }
                    else
                        _status = "Joint Control · authorization refused";
                    break;

                case DemoMode.SynergyControl:
                    _physicalLab.externalExperimentControl = true;
                    _physicalLab.autoRun = false;
                    if (_synergySourceMode == SynergySourceMode.ManualCoefficients)
                    {
                        if (AuthorizeManual())
                        {
                            bool restored = RestoreHandPoseState(preservedPose);
                            _status = (restored ? "Synergy · MANUAL coefficients" :
                                "Synergy · MANUAL pose restore refused") +
                                (_synergyBasis.IsSynthetic
                                    ? " · SYNTHETIC basis (software only)"
                                    : " · frozen basis");
                        }
                        else
                            _status = "Synergy · MANUAL authorization refused";
                    }
                    else
                    {
                        try
                        {
                            _host.ConfigureIntent(_synergyBasisAsset,
                                _synergyModelSourceId);
                            _ownsIntentSource = true;
                            Array.Clear(_lastModelSequences, 0, _lastModelSequences.Length);
                            bool wristRestored = AuthorizeManual() &&
                                RestoreWristStateOnly(preservedPose);
                            _status = "Synergy · INFERENCE fingers + MANUAL wrist" +
                                (wristRestored ? " · bilateral pose held" : " · wrist restore refused") +
                                " · source=" + _synergyModelSourceId +
                                (_synergyBasis.IsSynthetic
                                    ? " · SYNTHETIC basis (software only)"
                                    : " · frozen basis");
                        }
                        catch (Exception e)
                        {
                            _status = "Synergy · inference source refused (" + e.Message + ")";
                            return false;
                        }
                    }
                    break;

                case DemoMode.IkControl:
                    _physicalLab.externalExperimentControl = true;
                    _physicalLab.autoRun = false;
                    try
                    {
                        _host.ConfigureDirectControlIntent();
                        _ownsIntentSource = true;
                        Array.Clear(_lastIkSequences, 0, _lastIkSequences.Length);
                        Array.Clear(_lastIkResults, 0, _lastIkResults.Length);
                        bool wristRestored = AuthorizeManual() &&
                            RestoreWristStateOnly(preservedPose);
                        _status = "Target IK · MANUAL fingertip targets → INFERENCE proposal" +
                            (wristRestored ? " · bilateral wrist held" : " · wrist restore refused") +
                            " · software solver only";
                    }
                    catch (Exception e)
                    {
                        _status = "Target IK refused: " + e.Message;
                        return false;
                    }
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

        void ClearModeState(bool clearHandPose = true)
        {
            if (_ownsIntentSource && _host != null)
            {
                _host.ConfigureIntent(null);
                _ownsIntentSource = false;
            }
            if (_grant != null && _host != null)
                _host.RevokeAuthorizedInput(_grant);
            _grant = null;
            _manualAuthorizedThisMode = false;
            _status = string.Empty;
            if (clearHandPose)
            {
                _wristSetPerSide[0] = false;
                _wristSetPerSide[1] = false;
                Array.Clear(_wristPositions, 0, _wristPositions.Length);
                _wristRotations[0] = _wristRotations[1] = Quaternion.identity;
                Array.Copy(OpenControls(), _leftControls, 20);
                Array.Copy(OpenControls(), _rightControls, 20);
                Array.Clear(_lastSynergyResults, 0, _lastSynergyResults.Length);
                Array.Clear(_lastModelSequences, 0, _lastModelSequences.Length);
                Array.Clear(_lastIkResults, 0, _lastIkResults.Length);
                Array.Clear(_lastIkSequences, 0, _lastIkSequences.Length);
                for (int slot = 0; slot < 2; slot++)
                    _lastIkStatus[slot] = "no IK proposal";
                if (_synergyBasis != null)
                {
                    var openLatent = _synergyBasis.Encode(OpenControls());
                    for (int slot = 0; slot < 2; slot++)
                    {
                        _synergyCoefficients[slot] = (float[])openLatent.Clone();
                        _draftSynergyCoefficients[slot] = (float[])openLatent.Clone();
                    }
                }
            }
            // Draft UI follows the accepted cache on hand-mode transitions;
            // a user must still press Apply to change it.
            for (int slot = 0; slot < 2; slot++)
            {
                _draftWristPositions[slot] = _wristPositions[slot];
                _draftWristRotations[slot] = _wristRotations[slot];
            }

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

        HandPoseState[] CaptureHandPoseState()
        {
            var captured = new HandPoseState[2];
            for (int slot = 0; slot < captured.Length; slot++)
            {
                var hand = slot == 0 ? DemoHand.Left : DemoHand.Right;
                var pose = new HandPoseState
                {
                    Controls = Controls(hand),
                    HasWrist = _wristSetPerSide[slot],
                    WristPosition = _wristPositions[slot],
                    WristRotation = _wristRotations[slot]
                };

                // Prefer the Host's last routed state over UI/cache state.
                // This keeps mode transitions tied to what the sole writer
                // actually accepted and applied, including model output.
                if (TryGetSnapshot(RouterSide(hand), out var snapshot) &&
                    snapshot.Active && snapshot.ComposedControls20 != null &&
                    snapshot.ComposedControls20.Length == 20 &&
                    snapshot.RoutedEpoch == snapshot.Epoch &&
                    snapshot.RoutedRevision == snapshot.Revision)
                {
                    pose.Controls = (float[])snapshot.ComposedControls20.Clone();
                    pose.HasWrist = snapshot.HasWrist;
                    pose.WristPosition = snapshot.WristPositionM;
                    pose.WristRotation = snapshot.WristRotationXyzw;
                }
                captured[slot] = pose;
            }
            return captured;
        }

        void CacheCapturedHandPose(HandPoseState[] captured)
        {
            if (captured == null)
                return;
            for (int slot = 0; slot < captured.Length; slot++)
            {
                var pose = captured[slot];
                if (pose == null || pose.Controls == null || pose.Controls.Length != 20)
                    continue;
                Array.Copy(pose.Controls,
                    slot == 0 ? _leftControls : _rightControls, 20);
                _wristSetPerSide[slot] = pose.HasWrist;
                _wristPositions[slot] = pose.HasWrist
                    ? pose.WristPosition : Vector3.zero;
                _wristRotations[slot] = pose.HasWrist
                    ? pose.WristRotation : Quaternion.identity;
                if (_synergyBasis != null)
                {
                    _synergyCoefficients[slot] = _synergyBasis.Encode(pose.Controls);
                    _draftSynergyCoefficients[slot] =
                        (float[])_synergyCoefficients[slot].Clone();
                }
            }
        }

        bool RestoreHandPoseState(HandPoseState[] captured)
        {
            if (captured == null)
                return true;
            bool accepted = true;
            for (int slot = 0; slot < captured.Length; slot++)
            {
                var pose = captured[slot];
                if (pose == null || pose.Controls == null || pose.Controls.Length != 20)
                {
                    accepted = false;
                    continue;
                }
                var hand = slot == 0 ? DemoHand.Left : DemoHand.Right;
                bool sideAccepted = SubmitManualPose(hand, pose.Controls,
                    pose.HasWrist, pose.WristPosition, pose.WristRotation);
                accepted &= sideAccepted;
                if (sideAccepted)
                {
                    _draftWristPositions[slot] = pose.HasWrist
                        ? pose.WristPosition : Vector3.zero;
                    _draftWristRotations[slot] = pose.HasWrist
                        ? pose.WristRotation : Quaternion.identity;
                    if (_synergyBasis != null)
                    {
                        _synergyCoefficients[slot] = _synergyBasis.Encode(pose.Controls);
                        _draftSynergyCoefficients[slot] =
                            (float[])_synergyCoefficients[slot].Clone();
                    }
                }
            }
            return accepted;
        }

        bool RestoreWristStateOnly(HandPoseState[] captured)
        {
            if (captured == null)
                return true;
            bool accepted = true;
            for (int slot = 0; slot < captured.Length; slot++)
            {
                var pose = captured[slot];
                var hand = slot == 0 ? DemoHand.Left : DemoHand.Right;
                if (pose != null && pose.HasWrist)
                    accepted &= SubmitManualWristOnly(hand,
                        pose.WristPosition, pose.WristRotation);
                else
                {
                    _wristSetPerSide[slot] = false;
                    _wristPositions[slot] = Vector3.zero;
                    _wristRotations[slot] = Quaternion.identity;
                }
            }
            return accepted;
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
            _epoch++;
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
            int slot = Slot(hand);
            return SubmitManualPose(hand, controls20, _wristSetPerSide[slot],
                _wristPositions[slot], _wristRotations[slot]);
        }

        bool SubmitManualPose(DemoHand hand, float[] controls20, bool hasWrist,
            Vector3 wristPositionM, Quaternion wristRotation)
        {
            if (!IsManualControlMode || _grant == null || controls20 == null ||
                controls20.Length != 20)
                return false;
            var side = RouterSide(hand);
            var controls = (float[])controls20.Clone();
            _revision++;
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, StampFor(_revision), controls,
                hasWrist: hasWrist, wristPositionM: wristPositionM,
                wristRotationXyzw: wristRotation);
            // A finger command carries that side's accepted wrist in the same
            // frame. The router treats hasWrist=false as a clear, so omitting
            // it here would silently erase a previously accepted wrist pose.
            bool accepted = _host.TrySubmitAuthorizedInput(_grant, in frame, out var decision)
                && decision.Accepted;
            if (!accepted)
            {
                _revision--;
                return false;
            }
            _lastSubmitFrame = Time.frameCount;
            Array.Copy(controls, hand == DemoHand.Left ? _leftControls : _rightControls, 20);
            _wristSetPerSide[Slot(hand)] = hasWrist;
            _wristPositions[Slot(hand)] = hasWrist ? wristPositionM : Vector3.zero;
            _wristRotations[Slot(hand)] = hasWrist ? wristRotation : Quaternion.identity;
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
            if (_grant == null)
                return false;
            if (IsInferenceControlMode)
                return SubmitManualWristOnly(hand, positionM, rotation);
            if (!IsManualControlMode)
                return false;
            int slot = hand == DemoHand.Left ? 0 : 1;
            var side = hand == DemoHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
            // A wrist update must not touch the joint pose: the operator is
            // moving the hand, not resetting the fingers to open.
            var controls = (float[])(hand == DemoHand.Left ? _leftControls : _rightControls).Clone();
            _revision++;
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, StampFor(_revision), controls,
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
            _wristPositions[slot] = positionM;
            _wristRotations[slot] = rotation;
            _wristSetPerSide[slot] = true;
            return true;
        }

        bool SubmitManualWristOnly(DemoHand hand, Vector3 positionM,
            Quaternion rotation)
        {
            if (!IsInferenceControlMode || _grant == null)
                return false;
            int slot = Slot(hand);
            var frame = new AuthorizedHandInputFrame(RouterSide(hand),
                AuthorizedHandInputSource.Manual, ManualSourceId, _epoch,
                ++_revision, StampFor(_revision), null,
                hasWrist: true, wristPositionM: positionM,
                wristRotationXyzw: rotation, hasControls: false);
            bool accepted = _host.TrySubmitAuthorizedInput(_grant, in frame,
                    out var decision) && decision.Accepted;
            if (!accepted)
            {
                _revision--;
                return false;
            }
            _wristPositions[slot] = positionM;
            _wristRotations[slot] = rotation;
            _wristSetPerSide[slot] = true;
            _draftWristPositions[slot] = positionM;
            _draftWristRotations[slot] = rotation;
            return true;
        }

        /// <summary>
        /// Map calibrated anatomical PS/FE/RU channels into the existing
        /// independent wrist-pose input. The caller supplies the rotation
        /// from the calibrated forearm frame into the tracking-origin frame;
        /// the Demo's built-in control is explicitly software-reference.
        /// </summary>
        public bool SubmitAnatomicalWrist(DemoHand hand, Vector3 positionM,
            Quaternion trackingOriginFromForearm, AnatomicalWristPose pose)
        {
            if (!IsFiniteNormalizable(trackingOriginFromForearm))
            {
                _status = "Anatomical wrist refused: invalid tracking-origin calibration";
                return false;
            }
            int slot = Slot(hand);
            try
            {
                Quaternion forearmLocal = _wristMappers[slot].ComposeCommand(pose);
                Quaternion trackingOriginRotation =
                    trackingOriginFromForearm.normalized * forearmLocal;
                if (!SubmitWrist(hand, positionM, trackingOriginRotation))
                    return false;
                _draftAnatomicalWrist[slot] = pose;
                _status = "Anatomical wrist accepted · " +
                    _wristMappers[slot].Provenance + " · PS/FE/RU radians";
                return true;
            }
            catch (Exception e)
            {
                _status = "Anatomical wrist refused: " + e.Message;
                return false;
            }
        }

        /// <summary>Interactive Demo path using the declared software-reference axes.</summary>
        public bool SubmitSoftwareReferenceWrist(DemoHand hand,
            Vector3 positionM, AnatomicalWristPose pose) =>
            SubmitAnatomicalWrist(hand, positionM, Quaternion.identity, pose);

        static bool IsFiniteNormalizable(Quaternion q) =>
            !float.IsNaN(q.x) && !float.IsNaN(q.y) &&
            !float.IsNaN(q.z) && !float.IsNaN(q.w) &&
            !float.IsInfinity(q.x) && !float.IsInfinity(q.y) &&
            !float.IsInfinity(q.z) && !float.IsInfinity(q.w) &&
            q.sqrMagnitude > 1e-6f;

        /// <summary>
        /// Selects whether Synergy Control consumes manually entered
        /// coefficients through the MANUAL grant or coefficients supplied by
        /// an external model through VirtualHandHost's INFERENCE intent path.
        /// The UI never relabels manual sliders as a model prediction.
        /// </summary>
        public bool SetSynergySourceMode(SynergySourceMode sourceMode)
        {
            if (sourceMode != SynergySourceMode.ManualCoefficients &&
                sourceMode != SynergySourceMode.ModelPrediction)
                return false;
            if (!EnsureSynergyDecoder())
                return false;
            var previous = _synergySourceMode;
            if (previous == sourceMode)
                return true;
            _synergySourceMode = sourceMode;
            if (CurrentMode != DemoMode.SynergyControl ||
                EnterMode(DemoMode.SynergyControl))
                return true;
            // A failed source claim must not leave the controller claiming
            // the new mode while its previous producer has already been
            // revoked. Attempt to restore the prior producer through the same
            // mode-entry gate; the route remains fail-closed if that also fails.
            _synergySourceMode = previous;
            bool restored = EnterMode(DemoMode.SynergyControl);
            if (!restored)
                _status = "Synergy source switch refused; no source remains authorized";
            return false;
        }

        /// <summary>
        /// Bind the active model lane to one stable external producer ID.
        /// Changing it recreates the provider, which advances its epoch and
        /// requires fresh per-hand sequences.
        /// </summary>
        public bool SetSynergyModelSourceIdentity(string sourceId)
        {
            if (string.IsNullOrWhiteSpace(sourceId))
                return false;
            string next = sourceId.Trim();
            if (string.Equals(next, _synergyModelSourceId, StringComparison.Ordinal))
                return true;
            string previous = _synergyModelSourceId;
            _synergyModelSourceId = next;
            if (CurrentMode != DemoMode.SynergyControl ||
                _synergySourceMode != SynergySourceMode.ModelPrediction ||
                EnterMode(DemoMode.SynergyControl))
                return true;
            _synergyModelSourceId = previous;
            bool restored = EnterMode(DemoMode.SynergyControl);
            if (!restored)
                _status = "Synergy source identity refused; no source remains authorized";
            return false;
        }

        /// <summary>
        /// Decode user-entered latent coefficients, then submit the resulting
        /// 20 controls through the existing authorized MANUAL lane.
        /// </summary>
        public bool SubmitSynergyCoefficients(DemoHand hand, float[] coefficients)
        {
            if (CurrentMode != DemoMode.SynergyControl ||
                _synergySourceMode != SynergySourceMode.ManualCoefficients ||
                _grant == null || !EnsureSynergyDecoder())
                return false;
            HandSynergyDecodeResult decoded;
            try
            {
                decoded = _synergyDecoder.Decode(coefficients);
            }
            catch (Exception e)
            {
                _status = "Synergy coefficient frame refused: " + e.Message;
                return false;
            }
            if (!SubmitManual(hand, decoded.FinalOutput))
                return false;
            int slot = Slot(hand);
            _synergyCoefficients[slot] = (float[])coefficients.Clone();
            _draftSynergyCoefficients[slot] = (float[])coefficients.Clone();
            _lastSynergyResults[slot] = decoded;
            return true;
        }

        /// <summary>
        /// Accept one already-produced model frame through the existing Host
        /// intent provider. Sequence is per hand; MANUAL coefficients are
        /// rejected while the INFERENCE mode is selected.
        /// </summary>
        public bool SubmitModelPrediction(DemoHand hand, long sequence,
            float[] predictedCoefficients, float[] assistance, float authority,
            out HandSynergyDecodeResult result)
        {
            return SubmitModelPrediction(hand, sequence,
                Time.realtimeSinceStartupAsDouble, predictedCoefficients,
                assistance, authority, out result);
        }

        public bool SubmitModelPrediction(DemoHand hand, long sequence,
            double timestampS, float[] predictedCoefficients,
            float[] assistance, float authority,
            out HandSynergyDecodeResult result)
        {
            return SubmitModelPrediction(hand, sequence, _synergyModelSourceId,
                timestampS, predictedCoefficients, assistance, authority, out result);
        }

        public bool SubmitModelPrediction(DemoHand hand, long sequence,
            string sourceId, double timestampS, float[] predictedCoefficients,
            float[] assistance, float authority,
            out HandSynergyDecodeResult result)
        {
            result = null;
            if (CurrentMode != DemoMode.SynergyControl ||
                _synergySourceMode != SynergySourceMode.ModelPrediction ||
                !_ownsIntentSource || _host == null ||
                string.IsNullOrWhiteSpace(sourceId) ||
                sequence <= _lastModelSequences[Slot(hand)])
                return false;
            try
            {
                if (!_host.TrySubmitIntent(RouterSide(hand), sequence, sourceId,
                        timestampS, predictedCoefficients, assistance, authority,
                        out result) || result == null)
                {
                    _status = "INFERENCE frame refused: duplicate, stale, invalid, or disabled source";
                    result = null;
                    return false;
                }
                int slot = Slot(hand);
                _lastModelSequences[slot] = sequence;
                _lastSynergyResults[slot] = result;
                return true;
            }
            catch (Exception e)
            {
                _status = "INFERENCE frame refused: " + e.Message;
                result = null;
                return false;
            }
        }

        /// <summary>
        /// Solve one side's target set with the accepted H05 provider, then
        /// submit only a fully reachable proposal to the Host's INFERENCE
        /// lane. MANUAL targets never become device measurements.
        /// </summary>
        public bool SubmitIkTargets(DemoHand hand, long sequence,
            double timestampS, IList<FingertipIkTarget> targets,
            out FingertipIkResult result)
        {
            result = null;
            int slot = Slot(hand);
            if (CurrentMode != DemoMode.IkControl || !_ownsIntentSource ||
                _host == null || _ikProviders[slot] == null ||
                sequence <= _lastIkSequences[slot])
            {
                _lastIkStatus[slot] = "IK proposal refused: mode, solver, or sequence invalid";
                return false;
            }

            try
            {
                result = _ikProviders[slot].SolveTargets(targets, Controls(hand));
            }
            catch (Exception e)
            {
                _lastIkStatus[slot] = "IK target set refused: " + e.Message;
                return false;
            }
            if (!result.AllReached)
            {
                string detail = string.Empty;
                foreach (var tip in result.Tips)
                    if (!tip.Reached)
                        detail += (detail.Length == 0 ? "" : "; ") +
                            "digit " + tip.Digit + " " + tip.Refusal +
                            " residual=" + tip.ResidualM.ToString("F5") + "m";
                _lastIkStatus[slot] = "IK proposal refused: " + detail;
                return false;
            }

            if (!_host.TrySubmitControlProposal(RouterSide(hand), sequence,
                    timestampS, result.Controls, out string refusal))
            {
                _lastIkStatus[slot] = "IK proposal refused: " + refusal;
                return false;
            }

            _lastIkSequences[slot] = sequence;
            _lastIkResults[slot] = result;
            Array.Copy(result.Controls,
                hand == DemoHand.Left ? _leftControls : _rightControls, 20);
            _lastIkStatus[slot] = "INFERENCE accepted seq=" + sequence +
                " residual=" + MaxIkResidual(result).ToString("F5") + "m";
            return true;
        }

        static float MaxIkResidual(FingertipIkResult result)
        {
            float max = 0f;
            if (result?.Tips == null) return max;
            foreach (var tip in result.Tips)
                if (tip != null && tip.ResidualM > max)
                    max = tip.ResidualM;
            return max;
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
            if (!IsManualControlMode || _host == null)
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

        // Two frames can land in the same Unity tick (the held-pose stream and
        // an explicit operator submit share Time.unscaledTime), and the lane
        // demands a strictly increasing timestamp. Fold the monotonic revision
        // into sub-millisecond space instead of dropping one of the two frames.
        static double StampFor(long revision) => Time.unscaledTime + revision * 1e-6;

        /// <summary>Folds a 0..360 Euler readback to 0..360 for slider round-trips.</summary>
        static float NormalizeAngle(float degrees)
        {
            float value = degrees % 360f;
            if (value < 0f) value += 360f;
            return value;
        }

        void StreamHeldPose(SeatedHandSide side, float[] controls)
        {
            _revision++;
            // GLM-H06-110: the held stream now carries the SIDE-SPECIFIC
            // wrist (finger frames no longer omit wrist state when one was
            // submitted for that side).
            int slot = side == SeatedHandSide.Left ? 0 : 1;
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, StampFor(_revision),
                (float[])controls.Clone(), hasWrist: _wristSetPerSide[slot],
                wristPositionM: _wristPositions[slot],
                wristRotationXyzw: _wristRotations[slot]);
            if (_host.TrySubmitAuthorizedInput(_grant, in frame, out var decision) ||
                decision.Accepted)
                return;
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
            else if (CurrentMode == DemoMode.SynergyControl)
                DrawSynergyPanel();
            else if (CurrentMode == DemoMode.IkControl)
                DrawIkPanel();
            else if (CurrentMode == DemoMode.PhysicalGraspReplay ||
                     CurrentMode == DemoMode.InHandManipulationReplay)
                DrawReplayPanel();
            else if (CurrentMode == DemoMode.KeyboardPrototype)
                DrawKeyboardPanel();

            DrawStatePanel();
            GUILayout.EndVertical();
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

                // GLM-H06-110: per-side wrist editing (was one shared set of
                // sliders feeding both hands). Rework adds the three rotation
                // axes and a neutral reset per side.
                // r5 (hour15-recheck): sliders edit the DRAFT; the label and
                // the held stream reflect the ACCEPTED cache, which only
                // SubmitWrist's accept branch writes.
                int slot = hand == DemoHand.Left ? 0 : 1;
                GUILayout.Label(hand + " wrist (m, side-specific" +
                                (_wristSetPerSide[slot] ? ", set)" : ", unset)"));
                _draftWristPositions[slot] = new Vector3(
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].x, -0.2f, 0.2f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].y, -0.2f, 0.2f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].z, -0.2f, 0.2f, GUILayout.Width(200f)));
                Vector3 euler = _draftWristRotations[slot].eulerAngles;
                _draftWristRotations[slot] = Quaternion.Euler(
                    GUILayout.HorizontalSlider(NormalizeAngle(euler.x), 0f, 360f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(NormalizeAngle(euler.y), 0f, 360f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(NormalizeAngle(euler.z), 0f, 360f, GUILayout.Width(200f)));
                if (GUILayout.Button("Apply " + hand + " wrist pose"))
                    SubmitWrist(hand, _draftWristPositions[slot], _draftWristRotations[slot]);
                if (GUILayout.Button("Reset " + hand + " wrist to neutral"))
                {
                    // r3 (hour11 review): a wrist reset must clear ONLY the
                    // wrist channels - the fingers keep their current
                    // values (SubmitWrist re-uses the CURRENT finger
                    // controls on the same authorized frame).
                    // r5: the draft moves to neutral and the submit decides;
                    // the accepted cache changes only if the host accepts.
                    _draftWristPositions[slot] = Vector3.zero;
                    _draftWristRotations[slot] = Quaternion.identity;
                    SubmitWrist(hand, Vector3.zero, Quaternion.identity);
                }
                DrawAnatomicalWristPanel(hand);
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

        void DrawSynergyPanel()
        {
            if (!EnsureSynergyDecoder())
            {
                GUILayout.Label(_status);
                return;
            }
            GUILayout.Label("Frozen basis · rank " + _synergyBasis.Rank + " / 20 · " +
                (_synergyBasis.IsSynthetic
                    ? "SYNTHETIC BASIS · software movement only"
                    : "research basis · provenance recorded"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Manual coefficients"))
                SetSynergySourceMode(SynergySourceMode.ManualCoefficients);
            if (GUILayout.Button("External model prediction"))
                SetSynergySourceMode(SynergySourceMode.ModelPrediction);
            GUILayout.EndHorizontal();

            if (_synergySourceMode == SynergySourceMode.ManualCoefficients)
            {
                GUILayout.Label("Source: MANUAL · decoded controls still use the authorized Host lane");
                GUILayout.Label("Manual grant: " + (_grant != null ? "active" : "none") +
                    " · epoch " + _epoch + " · revision " + _revision);
                foreach (DemoHand hand in new[] { DemoHand.Left, DemoHand.Right })
                {
                    int slot = Slot(hand);
                    var draft = _draftSynergyCoefficients[slot];
                    if (draft == null || draft.Length != _synergyBasis.Rank)
                    {
                        draft = _synergyBasis.Encode(Controls(hand));
                        _draftSynergyCoefficients[slot] = draft;
                    }
                    GUILayout.Label(hand + " latent draft (normalized components):");
                    for (int i = 0; i < draft.Length; i++)
                    {
                        GUILayout.Label("component " + i + " = " + draft[i].ToString("F3"));
                        draft[i] = GUILayout.HorizontalSlider(draft[i], -1f, 1f,
                            GUILayout.Width(300f));
                    }
                    if (GUILayout.Button("Apply " + hand + " synergy"))
                        SubmitSynergyCoefficients(hand, (float[])draft.Clone());
                    if (_lastSynergyResults[slot] != null)
                        GUILayout.Label("Last decode: " +
                            (_lastSynergyResults[slot].IsSyntheticBasis
                                ? "SYNTHETIC / " : "FROZEN / ") +
                            "20 bounded controls · MANUAL source");
                }
            }
            else
            {
                GUILayout.Label("Source: INFERENCE · awaiting coefficients from " +
                    _synergyModelSourceId + ".");
                GUILayout.Label("This scene does not fabricate predictions or claim a device source.");
                GUILayout.Label("Bind a stable producer with SetSynergyModelSourceIdentity(id), then submit timestamped frames.");
                for (int slot = 0; slot < _lastSynergyResults.Length; slot++)
                {
                    var result = _lastSynergyResults[slot];
                    if (result != null)
                        GUILayout.Label((slot == 0 ? "L" : "R") + " inference seq=" +
                            _lastModelSequences[slot] + " authority=" + result.Authority.ToString("F2") +
                            " · assistance kept separate");
                }
            }
            foreach (DemoHand hand in new[] { DemoHand.Left, DemoHand.Right })
                DrawAnatomicalWristPanel(hand);
        }

        void DrawIkPanel()
        {
            if (!EnsureIkProviders())
            {
                GUILayout.Label(_status);
                return;
            }
            GUILayout.Label("MANUAL fingertip targets · metres in each Elena rig-root bind frame");
            GUILayout.Label("Solver output is INFERENCE; unreachable or stale proposals are refused.");
            GUILayout.Label("No spread, abduction, or palm-arch DOF is claimed by this H05 solver.");
            string[] digits = { "Thumb", "Index", "Middle", "Ring", "Little" };
            foreach (DemoHand hand in new[] { DemoHand.Left, DemoHand.Right })
            {
                int slot = Slot(hand);
                GUILayout.Label(hand + " · H05 DOF count " + _ikProviders[slot].DofCount);
                for (int digit = 0; digit < digits.Length; digit++)
                {
                    _ikTargetEnabled[slot][digit] = GUILayout.Toggle(
                        _ikTargetEnabled[slot][digit], digits[digit] + " target");
                    Vector3 offset = _draftIkOffsets[slot][digit];
                    GUILayout.Label("bind-frame offset x/y/z (m): " +
                        offset.x.ToString("F3") + " / " + offset.y.ToString("F3") +
                        " / " + offset.z.ToString("F3"));
                    _draftIkOffsets[slot][digit] = new Vector3(
                        GUILayout.HorizontalSlider(offset.x, -0.05f, 0.05f, GUILayout.Width(240f)),
                        GUILayout.HorizontalSlider(offset.y, -0.05f, 0.05f, GUILayout.Width(240f)),
                        GUILayout.HorizontalSlider(offset.z, -0.05f, 0.05f, GUILayout.Width(240f)));
                }
                if (GUILayout.Button("Solve and submit " + hand + " targets"))
                {
                    var targets = new List<FingertipIkTarget>();
                    for (int digit = 0; digit < digits.Length; digit++)
                        if (_ikTargetEnabled[slot][digit])
                            targets.Add(new FingertipIkTarget
                            {
                                Digit = digit,
                                Position = _ikProviders[slot].TipBindPosition(digit) +
                                           _draftIkOffsets[slot][digit]
                            });
                    if (targets.Count == 0)
                        _lastIkStatus[slot] = "IK proposal refused: select at least one target";
                    else
                        SubmitIkTargets(hand, _lastIkSequences[slot] + 1,
                            Time.realtimeSinceStartupAsDouble, targets, out _);
                }
                GUILayout.Label(_lastIkStatus[slot]);
                DrawAnatomicalWristPanel(hand);
            }
        }

        void DrawAnatomicalWristPanel(DemoHand hand)
        {
            int slot = Slot(hand);
            var pose = _draftAnatomicalWrist[slot];
            GUILayout.Label(hand + " anatomical wrist · " + WristMappingProvenance +
                " axes · PS / FE / RU in degrees");
            if (IsInferenceControlMode)
            {
                _draftWristPositions[slot] = new Vector3(
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].x, -0.2f, 0.2f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].y, -0.2f, 0.2f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].z, -0.2f, 0.2f, GUILayout.Width(200f)));
            }
            float ps = (float)(pose.PronationSupinationRad * Mathf.Rad2Deg);
            float fe = (float)(pose.FlexionExtensionRad * Mathf.Rad2Deg);
            float ru = (float)(pose.RadialUlnarRad * Mathf.Rad2Deg);
            GUILayout.Label("PS " + ps.ToString("F1") + "°");
            ps = GUILayout.HorizontalSlider(ps, -135f, 135f, GUILayout.Width(300f));
            GUILayout.Label("FE " + fe.ToString("F1") + "°");
            fe = GUILayout.HorizontalSlider(fe, -135f, 135f, GUILayout.Width(300f));
            GUILayout.Label("RU " + ru.ToString("F1") + "°");
            ru = GUILayout.HorizontalSlider(ru, -135f, 135f, GUILayout.Width(300f));
            _draftAnatomicalWrist[slot] = new AnatomicalWristPose
            {
                PronationSupinationRad = ps * Mathf.Deg2Rad,
                FlexionExtensionRad = fe * Mathf.Deg2Rad,
                RadialUlnarRad = ru * Mathf.Deg2Rad,
                ResidualRad = 0d,
            };
            if (GUILayout.Button("Apply software-reference PS/FE/RU for " + hand))
                SubmitSoftwareReferenceWrist(hand, _draftWristPositions[slot],
                    _draftAnatomicalWrist[slot]);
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
                case DemoMode.SynergyControl:
                    return _synergySourceMode == SynergySourceMode.ManualCoefficients
                        ? "MANUAL (Synergy coefficients → decoder)"
                        : "INFERENCE fingers + MANUAL wrist";
                case DemoMode.IkControl:
                    return "MANUAL targets → INFERENCE H05 solver + MANUAL wrist";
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
            if (!IsManualControlMode || _grant == null)
                return false;
            var side = hand == DemoHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
            var controls = (float[])(hand == DemoHand.Left ? _leftControls : _rightControls).Clone();
            _revision++;
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, StampFor(_revision), controls,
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
            return true;
        }
}
}
