using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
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
    [DefaultExecutionOrder(-6)] // Submit before HandInputRouter's Update.
    [DisallowMultipleComponent]
    public sealed class NeuralifeDemoController : MonoBehaviour
    {
        public enum DemoMode
        {
            JointControl = 0,
            PhysicalGraspReplay = 1,
            InHandManipulationReplay = 2,
            KeyboardPrototype = 3,
            FreeFinePinch = 4,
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

        sealed class ManualHand
        {
            public float[] Controls = OpenControls();
            public Pose DesiredWrist = Pose.identity;
            public Pose Wrist = Pose.identity;
            public Vector3 Euler;
            public bool HasWrist;
            public int LastSubmitFrame = -1;
        }

        readonly ManualHand[] _hands = { new ManualHand(), new ManualHand() };
        DemoHand _practiceHand;
        bool _oppositeView;
        Vector2 _pinchScroll;
        string _evidenceDirectory;
        string _editingField;
        string _editingText;
        int _heldFrames;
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
            if (contactDriver != null && contactDriver.statusText != null)
                contactDriver.statusText.gameObject.SetActive(false);

            foreach (var name in new[] {
                "ContactGraspStatus", "PhysicalGraspStatus",   // giant center texts
                "FiveFingerContactVisualization" })             // contact-normal lines
            {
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
            if (mode == DemoMode.FreeFinePinch && !_physicalLab.contactDriver.CanUseManualRoute)
            {
                _status = "Free Fine Pinch requires the lab's own tracked route to be free.";
                return false;
            }
            ClearModeState();
            // Mode-level input exclusivity (R20 output-ownership decision, A).
            // Ownership is claimed BEFORE the mode is entered, so a mode can
            // never run in a half-owned state where an authorized software
            // lane and a replay source both have a claim on the same rig.
            if ((mode == DemoMode.JointControl || mode == DemoMode.FreeFinePinch) &&
                !ClaimTrackedRouteForManual())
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

                case DemoMode.FreeFinePinch:
                    _physicalLab.externalExperimentControl = true;
                    _physicalLab.autoRun = false;
                    if (!AuthorizeManual() || !_physicalLab.StartManualFinePinch(_grant))
                    {
                        ReleaseManualGrant();
                        _status = "Free Fine Pinch could not open the manual tabletop.";
                        return false;
                    }
                    BeginPracticePose();
                    _evidenceDirectory = Path.Combine(Application.persistentDataPath, "FreeFinePinch",
                        DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                    _oppositeView = false;
                    FramePracticeCamera();
                    _status = "Choose either 30 mm ball by moving the selected hand.";
                    return true;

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
            ReleaseManualGrant();
            _status = string.Empty;
            foreach (var hand in _hands)
            {
                hand.HasWrist = false;
                hand.Wrist = hand.DesiredWrist = Pose.identity;
                hand.Euler = Vector3.zero;
                hand.LastSubmitFrame = -1;
                hand.Controls = OpenControls();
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
                _keyboardRoot.SetActive(false);
            _keyboardStep = 0;
            if (Camera.main != null)
                Camera.main.rect = new Rect(0f, 0f, 1f, 1f);
        }

        void OnDisable()
        {
            ReleaseManualGrant();
            if (_physicalLab != null && CurrentMode == DemoMode.FreeFinePinch)
                _physicalLab.StopManualFinePinch();
        }

        void ReleaseManualGrant()
        {
            if (_grant != null && _host != null)
                _host.RevokeAuthorizedInput(_grant);
            _grant = null;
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
            if (!AcceptsManualInput || _grant == null || (uint)hand >= _hands.Length ||
                controls20 == null ||
                controls20.Length != 20)
                return false;
            foreach (float value in controls20)
                if (!(value >= 0f && value <= 1f))
                    return false;
            Array.Copy(controls20, _hands[(int)hand].Controls, 20);
            return CurrentMode == DemoMode.FreeFinePinch || StreamHeldPose(hand);
        }

        /// <summary>Wrist pose for the same authorized lane (metres, whole quaternion).</summary>
        public bool SubmitWrist(DemoHand hand, Vector3 positionM, Quaternion rotation)
        {
            if (!AcceptsManualInput || _grant == null || (uint)hand >= _hands.Length ||
                !Finite(positionM.sqrMagnitude) ||
                !(Quaternion.Dot(rotation, rotation) > 0f) ||
                !Finite(Quaternion.Dot(rotation, rotation)))
                return false;
            var state = _hands[(int)hand];
            state.DesiredWrist = new Pose(positionM, rotation);
            Vector3 euler = rotation.eulerAngles;
            state.Euler = new Vector3(Mathf.DeltaAngle(0f, euler.x),
                Mathf.DeltaAngle(0f, euler.y), Mathf.DeltaAngle(0f, euler.z));
            state.HasWrist = true;
            if (CurrentMode == DemoMode.FreeFinePinch)
                return true;
            state.Wrist = state.DesiredWrist;
            return StreamHeldPose(hand);
        }

        bool AcceptsManualInput => CurrentMode == DemoMode.JointControl ||
                                   CurrentMode == DemoMode.FreeFinePinch;

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        /// <summary>Diagnostics only: how many frames the held pose streamed.</summary>
        public int HeldFrames => _heldFrames;
        public long LaneEpoch => _epoch;

        public float[] Controls(DemoHand hand) =>
            (float[])_hands[(int)hand].Controls.Clone();

        /// <summary>
        /// An authorized software lane is an input SOURCE, not a one-shot
        /// command: the router drops a lane whose last frame goes stale, so a
        /// slider the operator released would snap back to the open pose. Keep
        /// streaming the current pose while the lane is held, exactly like a
        /// device streaming at frame rate. Still the same single ingress.
        /// </summary>
        void Update()
        {
            if (!AcceptsManualInput || _host == null || _grant == null)
                return;
            if (CurrentMode == DemoMode.FreeFinePinch)
            {
                // Limit the operator's commanded speed, including after a slow render frame.
                // This uses only that hand's input, never a target or a contact result.
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.025f);
                foreach (var hand in _hands)
                {
                    hand.Wrist.position = Vector3.MoveTowards(hand.Wrist.position,
                        hand.DesiredWrist.position, dt * 0.030f);
                    hand.Wrist.rotation = Quaternion.RotateTowards(hand.Wrist.rotation,
                        hand.DesiredWrist.rotation, dt * 45f);
                }
            }
            _heldFrames++;
            if (_hands[0].LastSubmitFrame != Time.frameCount)
                StreamHeldPose(DemoHand.Left);
            if (_grant != null && _hands[1].LastSubmitFrame != Time.frameCount)
                StreamHeldPose(DemoHand.Right);
        }

        // Two frames can land in the same Unity tick (the held-pose stream and
        // an explicit operator submit share Time.unscaledTime), and the lane
        // demands a strictly increasing timestamp. Fold the monotonic revision
        // into sub-millisecond space instead of dropping one of the two frames.
        static double StampFor(long revision) => Time.unscaledTimeAsDouble + revision * 1e-6;

        bool StreamHeldPose(DemoHand hand)
        {
            var state = _hands[(int)hand];
            state.LastSubmitFrame = Time.frameCount;
            var side = hand == DemoHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
            _revision++;
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, StampFor(_revision),
                state.Controls, hasWrist: state.HasWrist,
                wristPositionM: state.Wrist.position, wristRotationXyzw: state.Wrist.rotation);
            if (_host.TrySubmitAuthorizedInput(_grant, in frame, out var decision) && decision.Accepted)
                return true;
            // A capability that was revoked or refused outright is spent; stop
            // streaming it. A lane preempted by a tracked source recovers on
            // its own once that source stops publishing, so it is left alone:
            // bumping the epoch here would spin every frame while the preempting
            // source is live.
            if (decision.Refusal == AuthorizedHandInputRefusal.GrantRevoked ||
                decision.Refusal == AuthorizedHandInputRefusal.Unauthorized ||
                decision.Refusal == AuthorizedHandInputRefusal.HostDisabled)
                _grant = null;
            return false;
        }

        void BeginPracticePose()
        {
            for (int i = 0; i < _hands.Length; i++)
            {
                var hand = _hands[i];
                var parked = new Vector3(i == 0 ? -0.24f : 0.24f, 0.16f, -0.43f);
                hand.Wrist = hand.DesiredWrist = new Pose(parked, Quaternion.identity);
                hand.HasWrist = true;
            }
            _practiceHand = DemoHand.Left;
        }

        void FramePracticeCamera()
        {
            var camera = Camera.main;
            if (camera == null)
                return;
            float panelWidth = Mathf.Min(0.48f, 375f / Screen.width);
            camera.rect = new Rect(panelWidth, 0f, 1f - panelWidth, 1f);
            Vector3 focus = new Vector3(0f, 0.065f, -0.29f);
            camera.transform.position = focus + (_oppositeView
                ? new Vector3(0.36f, 0.33f, -0.34f) : new Vector3(-0.16f, 0.51f, -0.39f));
            camera.transform.LookAt(focus);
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

        static readonly string[] ModeLabels =
            { "Joint Control", "Physical Replay", "In-Hand Replay", "Keyboard", "Free Fine Pinch" };

        void OnGUI()
        {
            float width = CurrentMode == DemoMode.FreeFinePinch ? 355f : 430f;
            GUILayout.BeginArea(new Rect(8f, 8f, width, Screen.height - 16f));
            GUILayout.BeginVertical("box");
            GUILayout.Label("Neuralife R20 · Unified Technical Demo", GUI.skin.box);
            GUILayout.Label("Mode: " + CurrentMode + (LabReady ? "" : " [lab not loaded]"));
            GUILayout.Label("Input lane: " + LaneForMode());
            GUILayout.Label(_status);

            int chosen = GUILayout.SelectionGrid((int)CurrentMode, ModeLabels, 2);
            if (chosen != (int)CurrentMode)
                EnterMode((DemoMode)chosen);

            if (CurrentMode == DemoMode.FreeFinePinch)
                DrawFreeFinePinchPanel();
            else
            {
                if (CurrentMode == DemoMode.JointControl)
                    DrawJointPanel();
                else if (CurrentMode == DemoMode.PhysicalGraspReplay ||
                         CurrentMode == DemoMode.InHandManipulationReplay)
                    DrawReplayPanel();
                else if (CurrentMode == DemoMode.KeyboardPrototype)
                    DrawKeyboardPanel();
                DrawStatePanel();
            }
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
                ManualHand state = _hands[(int)hand];
                Vector3 p = state.DesiredWrist.position;
                state.DesiredWrist.position = new Vector3(
                    GUILayout.HorizontalSlider(p.x, -0.2f, 0.2f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(p.y, -0.2f, 0.2f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(p.z, -0.2f, 0.2f, GUILayout.Width(200f)));
                if (GUILayout.Button("Apply " + hand + " wrist"))
                    SubmitWrist(hand, state.DesiredWrist.position, state.DesiredWrist.rotation);
            }
            if (GUILayout.Button("Natural / open pose"))
            {
                SubmitManual(DemoHand.Left, OpenControls());
                SubmitManual(DemoHand.Right, OpenControls());
            }
            if (GUILayout.Button("Save pose (memory)"))
                _savedPose = true;
            if (_savedPose && GUILayout.Button("Restore saved pose"))
            {
                if (_savedLeft != null) SubmitManual(DemoHand.Left, _savedLeft);
                if (_savedRight != null) SubmitManual(DemoHand.Right, _savedRight);
            }
        }

        bool _savedPose;
        float[] _savedLeft;
        float[] _savedRight;

        static readonly string[] PracticeHands = { "Left", "Right" };
        static readonly string[] PinchChannels =
        {
            "Thumb CMC", "Thumb MCP", "Thumb IP", "Opposition",
            "Index MCP", "Index PIP", "Index DIP", "Index spread",
        };

        void DrawFreeFinePinchPanel()
        {
            _pinchScroll = GUILayout.BeginScrollView(_pinchScroll);
            _practiceHand = (DemoHand)GUILayout.Toolbar((int)_practiceHand, PracticeHands);
            var hand = _hands[(int)_practiceHand];
            Vector3 position = hand.DesiredWrist.position;
            GUILayout.Label("Wrist position (mm)");
            position.x = PrecisionSlider("X", position.x * 1000f, -520f, 520f, 1f, "F0") / 1000f;
            position.y = PrecisionSlider("Y", position.y * 1000f, -80f, 420f, 1f, "F0") / 1000f;
            position.z = PrecisionSlider("Z", position.z * 1000f, -580f, 460f, 1f, "F0") / 1000f;
            GUILayout.Label("Wrist rotation (degrees)");
            hand.Euler.x = PrecisionSlider("Pitch", hand.Euler.x, -180f, 180f, 1f, "F0");
            hand.Euler.y = PrecisionSlider("Yaw", hand.Euler.y, -180f, 180f, 1f, "F0");
            hand.Euler.z = PrecisionSlider("Roll", hand.Euler.z, -180f, 180f, 1f, "F0");
            hand.DesiredWrist = new Pose(position, Quaternion.Euler(hand.Euler));

            for (int i = 0; i < PinchChannels.Length; i++)
                hand.Controls[i] = PrecisionSlider(PinchChannels[i], hand.Controls[i], 0f, 1f, 0.01f, "F2");
            if (GUILayout.Button("Open selected hand"))
                hand.Controls = OpenControls();

            GUILayout.Label("Physics step " + _executor.LastPhysicsStepSequence);
            GUILayout.Label(PracticeObjectState(404, "Blue") + "  |  " + PracticeObjectState(405, "Amber"));
            GUILayout.Label(PracticeClearance());
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Change view"))
            {
                _oppositeView = !_oppositeView;
                FramePracticeCamera();
            }
            if (GUILayout.Button("Capture Game view"))
                SavePracticeEvidence(screenshot: true);
            if (GUILayout.Button("Export traces"))
                SavePracticeEvidence(screenshot: false);
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();
        }

        float PrecisionSlider(string label, float value, float min, float max, float step,
                              string format)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(91f));
            if (GUILayout.Button("–", GUILayout.Width(24f)))
                value -= step;
            value = GUILayout.HorizontalSlider(value, min, max, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("+", GUILayout.Width(24f)))
                value += step;
            string name = _practiceHand + label;
            bool focused = GUI.GetNameOfFocusedControl() == name;
            Event e = Event.current;
            bool commit = focused && e.type == EventType.KeyDown &&
                (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
            GUI.SetNextControlName(name);
            string edited = GUILayout.TextField(focused && _editingField == name
                ? _editingText : value.ToString(format, CultureInfo.InvariantCulture), GUILayout.Width(46f));
            if (GUI.GetNameOfFocusedControl() == name)
            {
                _editingField = name;
                _editingText = edited;
            }
            if (commit)
            {
                if (float.TryParse(edited, NumberStyles.Float, CultureInfo.InvariantCulture,
                    out float parsed) && Finite(parsed))
                    value = parsed;
                GUI.FocusControl(null);
                _editingField = null;
                if (e.type != EventType.Used)
                    e.Use();
            }
            GUILayout.EndHorizontal();
            return Mathf.Clamp(value, min, max);
        }

        string PracticeObjectState(int objectId, string name) =>
            _host.TryGetGraspOwner(objectId, out var owner, out var mode)
                ? name + " " + owner + "/" + mode + (_executor.TryGetBinding(objectId, out _)
                    ? " bound" : " unbound")
                : name + " free";

        string PracticeClearance()
        {
            var records = _physicalLab.contactDriver.Records;
            ContactGraspLabDriver.TraceRecord index = null;
            for (int i = records.Count - 1; i >= 0 &&
                 records[i].FixedStepIndex == (long)_executor.LastPhysicsStepSequence; i--)
            {
                var row = records[i];
                if (row.RecordKind != "geometry" || (int)row.Hand != (int)_practiceHand)
                    continue;
                if (row.Finger == FingerContactFinger.Index)
                    index = row;
                if (row.Finger == FingerContactFinger.Thumb && index != null && row.GeometryValidity)
                {
                    return (row.ObjectId == 404 ? "Blue" : "Amber") +
                        $"  thumb {row.SignedDistanceM * 1000f:F1}  index {index.SignedDistanceM * 1000f:F1} mm" +
                        (row.Validity ? "" : "\n" + row.InvalidReason.Replace('_', ' '));
                }
            }
            return "Waiting for the selected hand";
        }

        void SavePracticeEvidence(bool screenshot)
        {
            if (string.IsNullOrEmpty(_evidenceDirectory))
                return;
            Directory.CreateDirectory(_evidenceDirectory);
            if (screenshot)
            {
                string label = _practiceHand.ToString().ToLowerInvariant() + "-" +
                    _executor.LastPhysicsStepSequence.ToString("D6");
                string path = Path.Combine(_evidenceDirectory, label + ".png");
                ScreenCapture.CaptureScreenshot(path);
                _status = "Screenshot requested: " + label;
            }
            else
            {
                _physicalLab.Export(Path.Combine(_evidenceDirectory, "free-fine-pinch.ndjson"));
                GUIUtility.systemCopyBuffer = _evidenceDirectory;
                _status = "Traces saved. Folder copied.";
            }
        }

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
                case DemoMode.FreeFinePinch: return "MANUAL / inferred contact / Unity physics";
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
            _savedPose = true;
            return true;
        }

        public bool RestorePose()
        {
            if (!_savedPose || _savedLeft == null || _savedRight == null)
                return false;
            return SubmitManual(DemoHand.Left, _savedLeft) &
                   SubmitManual(DemoHand.Right, _savedRight);
        }
    }
}
