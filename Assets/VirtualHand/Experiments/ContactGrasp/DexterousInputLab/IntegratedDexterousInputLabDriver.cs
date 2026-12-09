using System;
using System.Globalization;
using System.IO;
using System.Text;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Tracking;
using UnityEngine;
using UnityEngine.Serialization;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    [Serializable]
    public struct KeyboardVisualKey
    {
        public int ObjectId;
        public Renderer KeyRenderer;
        public bool IsHomeRow;
        [FormerlySerializedAs("SampleKeycap")] public KeyboardKeycapVisual Keycap;
    }

    /// <summary>
    /// User-facing mode, camera, trial and export controls for the single
    /// DexterousInputLab scene. It owns no pose or contact state machine.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Dexterous Input Lab Driver")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(30)]
    public sealed class IntegratedDexterousInputLabDriver : MonoBehaviour
    {
        public VirtualHandHost host;
        public HandInputRouter inputRouter;
        public XRHandsPoseProvider trackedProvider;
        public InteractiveHandPoseController softwarePoseSource;
        public HostContactBatchRouter contactRouter;
        public DexterousInputLabBridge keyboard;
        public PianoLabSceneDriver piano;
        public Camera firstPersonCamera;
        public Camera externalCamera;
        [Tooltip("External observer position in the logical keyboard board frame.")]
        public Vector3 externalViewOffset = new Vector3(0.28f, 0.90f, -0.32f);
        [Tooltip("External observer aim point in the logical keyboard board frame.")]
        public Vector3 externalViewLookAtOffset = new Vector3(0.10f, 0.01f, 0.045f);
        public KeyboardVisualKey[] keyboardVisuals = Array.Empty<KeyboardVisualKey>();
        public Transform[] keyboardModeVisualRoots = Array.Empty<Transform>();
        public KeyboardVisualKey[] nineKeyVisuals = Array.Empty<KeyboardVisualKey>();
        public Transform[] nineKeyModeVisualRoots = Array.Empty<Transform>();
        public Transform[] pianoModeVisualRoots = Array.Empty<Transform>();
        [HideInInspector] public Font surfaceLabelFont;
        [HideInInspector] public Material surfaceLabelMaterial;

        [TextArea(1, 3)] public string referenceText = "neuralife";
        [TextArea(1, 3)] public string nineKeyReferenceText = "159";
        public string exportDirectory = "DexterousInputLab";
        public bool showDiagnostics;

        private bool IsNineKeyMode => contactRouter != null && contactRouter.UsesNineKey;
        private string CurrentReferenceText => IsNineKeyMode ? nineKeyReferenceText : referenceText;

        private MaterialPropertyBlock _propertyBlock;
        private Vector2 _diagnosticsScrollPosition;
        private string _lastExportPath = string.Empty;
        private string _lastScreenshotPath = string.Empty;
        private string _uiError = string.Empty;
        private string _view = "FirstPerson";
        private bool _trialStarted;
        private bool _trialEnded;
        private double _trialStartTime;
        private double _trialEndTime;
        private bool _pendingTrialStart;
        private bool _pendingSessionReset;
        private string _pendingTrialReferenceText = string.Empty;
        private string _trialReferenceText = string.Empty;
        private int _lastRenderedMode = -1;
        private int _exportCount;
        private string _samplerBindingStatus = "not_checked";

        public bool TrialStarted => _trialStarted;
        public bool TrialEnded => _trialEnded;
        public string LastExportPath => _lastExportPath;
        public string LastScreenshotPath => _lastScreenshotPath;
        public string UiError => _uiError;
        public int ExportCount => _exportCount;
        public bool SoftwareReplayContactAuthorized { get; private set; }
        public string SoftwareReplayContactRefusal { get; private set; } = string.Empty;

        private void Awake()
        {
            _propertyBlock = new MaterialPropertyBlock();
            BindSceneContactSamplers();
            if (trackedProvider != null && softwarePoseSource != null &&
                trackedProvider.AttachedSource == null)
                trackedProvider.SetSource(softwarePoseSource);
            RefreshSoftwareReplayContactAuthority();
            ApplyView();
            RefreshModeVisuals(force: true);
        }

        private void OnEnable()
        {
            if (surfaceLabelFont == null || surfaceLabelMaterial == null) return;
            Font.textureRebuilt += RefreshSurfaceLabelAtlas;
            RefreshSurfaceLabelAtlas(surfaceLabelFont);
        }

        private void RefreshSurfaceLabelAtlas(Font font)
        {
            if (font == surfaceLabelFont && surfaceLabelMaterial != null)
                surfaceLabelMaterial.mainTexture = font.material.mainTexture;
        }

        /// <summary>
        /// Rebind the existing scene Elena samplers by their declared hand identity
        /// if Unity deserializes either scene reference as null. This only repairs
        /// references on the existing public contact router; it creates no sampler
        /// and does not own contact state.
        /// </summary>
        private void BindSceneContactSamplers()
        {
            if (contactRouter == null) return;
            Neuralife.VirtualHand.Interaction.Geometry.ElenaSkinContactSampler[] current =
                contactRouter.handSamplers;
            if (current != null && current.Length == 2 &&
                current[0] != null && current[1] != null)
            {
                _samplerBindingStatus = "serialized_pair_present";
                return;
            }

            Neuralife.VirtualHand.Interaction.Geometry.ElenaSkinContactSampler[] discovered =
                FindObjectsOfType<Neuralife.VirtualHand.Interaction.Geometry.ElenaSkinContactSampler>(true);
            Neuralife.VirtualHand.Interaction.Geometry.ElenaSkinContactSampler left = null;
            Neuralife.VirtualHand.Interaction.Geometry.ElenaSkinContactSampler right = null;
            int leftCount = 0;
            int rightCount = 0;
            for (int i = 0; i < discovered.Length; i++)
            {
                Neuralife.VirtualHand.Interaction.Geometry.ElenaSkinContactSampler sampler =
                    discovered[i];
                if (sampler == null) continue;
                if (sampler.hand == Neuralife.VirtualHand.Interaction.FingerContactHand.Left)
                {
                    left = sampler;
                    leftCount++;
                }
                else if (sampler.hand == Neuralife.VirtualHand.Interaction.FingerContactHand.Right)
                {
                    right = sampler;
                    rightCount++;
                }
            }

            _samplerBindingStatus = "found=" + discovered.Length +
                " left=" + leftCount + " right=" + rightCount;
            if (leftCount == 1 && rightCount == 1)
            {
                contactRouter.handSamplers = new[] { left, right };
                _samplerBindingStatus += " rebound_by_identity";
            }
        }

        private void Update()
        {
            RefreshSoftwareReplayContactAuthority();
            RefreshModeVisuals();
            RefreshKeyboardFeedback(keyboardVisuals);
            RefreshKeyboardFeedback(nineKeyVisuals);
        }

        private void OnDisable()
        {
            Font.textureRebuilt -= RefreshSurfaceLabelAtlas;
            if (keyboard != null && host != null)
                keyboard.ConfigureSoftwareReplayContactAuthority(host, trackedProvider,
                    softwarePoseSource, false, out _);
            SoftwareReplayContactAuthorized = false;
        }

        private void RefreshSoftwareReplayContactAuthority()
        {
            if (keyboard == null || host == null)
            {
                SoftwareReplayContactAuthorized = false;
                SoftwareReplayContactRefusal = "lab_consumer_or_host_unavailable";
                return;
            }

            SoftwareReplayContactAuthorized = keyboard.ConfigureSoftwareReplayContactAuthority(
                host, trackedProvider, softwarePoseSource, true,
                out string refusal);
            SoftwareReplayContactRefusal = refusal;
        }

        private void LateUpdate()
        {
            if (_pendingTrialStart && contactRouter != null &&
                contactRouter.ActiveObjectByActor.Count == 0)
            {
                string referenceSnapshot = _pendingTrialReferenceText;
                _pendingTrialStart = false;
                ResetSessionData();
                _trialReferenceText = referenceSnapshot;
                _pendingTrialReferenceText = string.Empty;
                _trialStartTime = Time.realtimeSinceStartupAsDouble;
                _trialStarted = true;
                _trialEnded = false;
            }
            if (_pendingSessionReset && contactRouter != null &&
                contactRouter.ActiveObjectByActor.Count == 0)
            {
                _pendingSessionReset = false;
                ResetSessionData();
            }
        }

        public void SetMode(DexterousInputLabMode mode)
        {
            if (contactRouter == null || !Enum.IsDefined(typeof(DexterousInputLabMode), mode)) return;
            contactRouter.SetMode(mode);
            RefreshModeVisuals(force: true);
        }

        public bool SetKeyboardTouchMode(KeyboardTouchMode mode)
        {
            if (keyboard == null || !Enum.IsDefined(typeof(KeyboardTouchMode), mode)) return false;
            if (keyboard.TouchMode == mode) return true;
            if (contactRouter != null) contactRouter.CancelContactsForModeChange();
            return keyboard.SetTouchMode(mode);
        }

        public void SetView(bool firstPerson)
        {
            _view = firstPerson ? "FirstPerson" : "External";
            ApplyView();
        }

        public void SetCalibrationMode(bool enabled)
        {
            if (softwarePoseSource != null)
                softwarePoseSource.showPoseControls = enabled;
            showDiagnostics = enabled;
        }

        private void ApplyView()
        {
            bool firstPerson = _view == "FirstPerson";
            if (firstPersonCamera != null) firstPersonCamera.enabled = firstPerson;
            if (externalCamera != null)
            {
                if (!firstPerson && contactRouter != null && contactRouter.board != null)
                {
                    Transform board = contactRouter.board;
                    Vector3 position = board.TransformPoint(externalViewOffset);
                    Vector3 target = board.TransformPoint(externalViewLookAtOffset);
                    Vector3 direction = target - position;
                    if (direction.sqrMagnitude > 1e-8f)
                        externalCamera.transform.SetPositionAndRotation(position,
                            Quaternion.LookRotation(direction, board.up));
                }
                externalCamera.enabled = !firstPerson;
            }
        }

        private void RefreshModeVisuals(bool force = false)
        {
            if (contactRouter == null) return;
            int mode = (int)contactRouter.Mode;
            if (!force && mode == _lastRenderedMode) return;

            SetModeVisualRoots(keyboardModeVisualRoots, contactRouter.UsesQwerty);
            SetModeVisualRoots(nineKeyModeVisualRoots, contactRouter.UsesNineKey);
            SetModeVisualRoots(pianoModeVisualRoots, contactRouter.UsesPiano);
            _lastRenderedMode = mode;
        }

        private static void SetModeVisualRoots(Transform[] roots, bool visible)
        {
            if (roots == null) return;
            for (int i = 0; i < roots.Length; i++)
            {
                Transform root = roots[i];
                if (root == null) continue;
                Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
                for (int j = 0; j < renderers.Length; j++)
                    if (renderers[j] != null) renderers[j].enabled = visible;
            }
        }

        public void BeginTrial()
        {
            if (contactRouter != null)
                contactRouter.CancelContactsForModeChange();
            _pendingTrialReferenceText = CurrentReferenceText ?? string.Empty;
            _pendingTrialStart = true;
            _pendingSessionReset = false;
        }

        public void EndTrial()
        {
            if (!_trialStarted || _trialEnded) return;
            _trialEndTime = Time.realtimeSinceStartupAsDouble;
            _trialEnded = true;
        }

        public void ResetSession()
        {
            if (contactRouter != null)
                contactRouter.CancelContactsForModeChange();
            _pendingTrialReferenceText = string.Empty;
            _pendingSessionReset = true;
            _pendingTrialStart = false;
        }

        private void ResetSessionData()
        {
            if (keyboard != null) keyboard.ResetSession();
            if (piano != null) piano.Initialize();
            _trialStarted = false;
            _trialEnded = false;
            _trialStartTime = 0d;
            _trialEndTime = 0d;
            _trialReferenceText = string.Empty;
            _pendingTrialReferenceText = string.Empty;
            _lastExportPath = string.Empty;
            _uiError = string.Empty;
        }

        public string ExportNow()
        {
            if (keyboard == null || piano == null)
            {
                _uiError = "Keyboard or piano consumer is unavailable.";
                return string.Empty;
            }
            double end = _trialEnded ? _trialEndTime : Time.realtimeSinceStartupAsDouble;
            double elapsed = _trialStarted || _trialEnded
                ? Math.Max(0d, end - _trialStartTime) : double.NaN;
            bool keyboardMetricsApplicable = contactRouter == null ||
                contactRouter.Mode == DexterousInputLabMode.Keyboard || IsNineKeyMode;
            string referenceForExport = _trialStarted
                ? _trialReferenceText
                : _pendingTrialStart ? _pendingTrialReferenceText : CurrentReferenceText;
            string textJson = keyboard.ExportTrace(referenceForExport,
                keyboard.Text, elapsed, keyboardMetricsApplicable,
                IsNineKeyMode ? (KeyboardTouchMode?)KeyboardTouchMode.FreeTouch : null);
            string pianoJson = piano.ExportTrace();
            var document = new StringBuilder(textJson.Length + pianoJson.Length + 320)
                .Append("{\"schema\":\"neuralife.dexterous-input-lab/1\"")
                .Append(",\"run_id\":\"CODEX-H12-005\"")
                .Append(",\"mode\":\"").Append(contactRouter != null ? contactRouter.Mode : DexterousInputLabMode.Keyboard).Append("\"")
                .Append(",\"view\":\"").Append(_view).Append("\"")
                .Append(",\"trial_started\":").Append(_trialStarted ? "true" : "false")
                .Append(",\"trial_ended\":").Append(_trialEnded ? "true" : "false")
                .Append(",\"elapsed_seconds\":").Append(NumberOrNull(elapsed))
                .Append(",\"pose_source\":\"").Append(Escape(PoseSourceLabel())).Append("\"")
                .Append(",\"contact_authority\":\"")
                .Append(SoftwareReplayContactAuthorized ? "software_replay" :
                    trackedProvider != null && trackedProvider.IsActive && trackedProvider.SourceCategory == "device"
                        ? "trusted_device" : "unavailable")
                .Append("\"")
                .Append(",\"contact_authority_refusal\":\"")
                .Append(Escape(SoftwareReplayContactRefusal)).Append("\"")
                .Append(",\"measured_device_input\":")
                .Append(trackedProvider != null && trackedProvider.IsActive && trackedProvider.SourceCategory == "device" ? "true" : "false")
                .Append(",\"automatic_assistance_participated\":")
                .Append(HasAutomaticAssistanceParticipation() ? "true" : "false")
                .Append(",\"contact_router\":")
                .Append(contactRouter != null ? contactRouter.ExportDiagnostics() : "null")
                .Append(",\"keyboard\":").Append(textJson)
                .Append(",\"piano\":").Append(pianoJson)
                .Append('}');

            string directory = Path.Combine(Application.persistentDataPath,
                string.IsNullOrWhiteSpace(exportDirectory) ? "DexterousInputLab" : exportDirectory);
            Directory.CreateDirectory(directory);
            string file = "DexterousInputLab_" + DateTime.UtcNow.ToString(
                "yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture) + ".json";
            string path = Path.Combine(directory, file);
            File.WriteAllText(path, document.ToString(), Encoding.UTF8);
            _lastExportPath = path;
            _uiError = string.Empty;
            _exportCount++;
            return path;
        }

        private bool HasAutomaticAssistanceParticipation()
        {
            if (keyboard != null)
            {
                var keyboardEvents = keyboard.Trace;
                for (int i = 0; i < keyboardEvents.Count; i++)
                    if (keyboardEvents[i].AssistanceActive) return true;
            }

            if (piano != null && piano.Player != null)
            {
                var pianoEvents = piano.Player.RawInput;
                for (int i = 0; i < pianoEvents.Count; i++)
                    if (pianoEvents[i].AssistanceActive) return true;
            }

            return false;
        }

        /// <summary>Saves the current live Game view image beside this run's data exports.</summary>
        public string CaptureScreenshot()
        {
            string directory = Path.Combine(Application.persistentDataPath,
                string.IsNullOrWhiteSpace(exportDirectory) ? "DexterousInputLab" : exportDirectory);
            Directory.CreateDirectory(directory);
            string file = "DexterousInputLab_Screen_" + DateTime.UtcNow.ToString(
                "yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture) + ".png";
            _lastScreenshotPath = Path.Combine(directory, file);
            ScreenCapture.CaptureScreenshot(_lastScreenshotPath);
            return _lastScreenshotPath;
        }

        private string PoseSourceLabel()
        {
            if (trackedProvider == null) return "unavailable";
            if (trackedProvider.SourceCategory == "device") return "authorized_tracked_device";
            return softwarePoseSource != null && trackedProvider.SourceCategory == "replay"
                ? softwarePoseSource.ControlSourceLabel : trackedProvider.SourceCategory;
        }

        private void RefreshKeyboardFeedback(KeyboardVisualKey[] visuals)
        {
            if (contactRouter == null || visuals == null || visuals.Length == 0) return;
            if (_propertyBlock == null) _propertyBlock = new MaterialPropertyBlock();
            for (int i = 0; i < visuals.Length; i++)
            {
                KeyboardVisualKey key = visuals[i];
                Renderer renderer = key.KeyRenderer;
                if (renderer == null) continue;
                bool active = contactRouter.GetActiveHolders(key.ObjectId) > 0;
                Color restColor = key.IsHomeRow
                    ? new Color(0.98f, 0.77f, 0.36f)
                    : new Color(0.92f, 0.94f, 0.96f);
                if (key.Keycap != null)
                {
                    if (!contactRouter.TryGetKeyboardTravel(key.ObjectId, out float travelM))
                        travelM = active ? KeyboardKeycapVisual.MaxTravelM : 0f;
                    key.Keycap.SetTravel(travelM);
                    restColor = renderer.sharedMaterial.color;
                }
                _propertyBlock.Clear();
                _propertyBlock.SetColor("_Color", active ? new Color(0.16f, 0.82f, 0.86f) : restColor);
                renderer.SetPropertyBlock(_propertyBlock);
            }
        }

        private void OnGUI()
        {
            if (contactRouter == null || keyboard == null) return;
            // Keep the optional contact, fingertip and consumer counters in
            // view at the lab's 16:9 runtime scale. The diagnostic details can
            // exceed smaller Game views, so only that optional section scrolls.
            float panelWidth = Mathf.Min(760f, Screen.width - 20f);
            float panelHeight = showDiagnostics ? Screen.height - 20f : 255f;
            GUILayout.BeginArea(new Rect((Screen.width - panelWidth) * 0.5f, 10,
                panelWidth, panelHeight), GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Dexterous Input Lab", GUI.skin.label);
            if (GUILayout.Button("Keyboard", GUILayout.Width(77))) SetMode(DexterousInputLabMode.Keyboard);
            if (nineKeyVisuals.Length > 0 && GUILayout.Button("9-key", GUILayout.Width(54)))
                SetMode(DexterousInputLabMode.NineKey);
            if (GUILayout.Button("Piano", GUILayout.Width(62))) SetMode(DexterousInputLabMode.Piano);
            if (GUILayout.Button("Free practice", GUILayout.Width(86))) SetMode(DexterousInputLabMode.FreePractice);
            if (GUILayout.Button(_view == "FirstPerson" ? "External view" : "First-person", GUILayout.Width(95)))
                SetView(_view != "FirstPerson");
            if (GUILayout.Button(softwarePoseSource != null && softwarePoseSource.showPoseControls
                    ? "Close hand controls" : "Hand controls", GUILayout.Width(121)))
                SetCalibrationMode(softwarePoseSource == null || !softwarePoseSource.showPoseControls);
            if (GUILayout.Button(showDiagnostics ? "Hide diagnostics" : "Diagnostics", GUILayout.Width(104)))
                showDiagnostics = !showDiagnostics;
            GUILayout.EndHorizontal();

            if (IsNineKeyMode)
            {
                GUILayout.Label("Touch mode: any fingertip");
            }
            else if (contactRouter.Mode != DexterousInputLabMode.Piano)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Touch mode", GUILayout.Width(95));
                string freeTouchLabel = keyboard.TouchMode == KeyboardTouchMode.FreeTouch
                    ? "Free touch ✓" : "Free touch";
                string standardTouchLabel = keyboard.TouchMode == KeyboardTouchMode.StandardTouchTyping
                    ? "Standard touch typing ✓" : "Standard touch typing";
                if (GUILayout.Button(freeTouchLabel, GUILayout.Width(130)))
                    SetKeyboardTouchMode(KeyboardTouchMode.FreeTouch);
                if (GUILayout.Button(standardTouchLabel, GUILayout.Width(180)))
                    SetKeyboardTouchMode(KeyboardTouchMode.StandardTouchTyping);
                GUILayout.EndHorizontal();
            }

            GUILayout.BeginHorizontal();
            bool referenceLocked = _pendingTrialStart || (_trialStarted && !_trialEnded);
            GUILayout.Label(_trialEnded || _pendingTrialStart ? "Next reference" : "Reference",
                GUILayout.Width(95));
            if (referenceLocked)
            {
                string visibleReference = _pendingTrialStart
                    ? _pendingTrialReferenceText : _trialReferenceText;
                GUILayout.Label(visibleReference ?? string.Empty, GUI.skin.textField,
                    GUILayout.MinWidth(120));
            }
            else
            {
                string editedReference = GUILayout.TextField(CurrentReferenceText ?? string.Empty,
                    GUILayout.MinWidth(120));
                if (IsNineKeyMode) nineKeyReferenceText = editedReference;
                else referenceText = editedReference;
            }
            if (!_trialStarted || _trialEnded)
            {
                if (GUILayout.Button(_trialEnded ? "New trial" : "Start trial", GUILayout.Width(95))) BeginTrial();
            }
            else if (GUILayout.Button("End trial", GUILayout.Width(95))) EndTrial();
            if (GUILayout.Button("Reset", GUILayout.Width(70))) ResetSession();
            if (showDiagnostics)
            {
                if (GUILayout.Button("Export", GUILayout.Width(70))) ExportNow();
                if (GUILayout.Button("Screenshot", GUILayout.Width(90))) CaptureScreenshot();
            }
            GUILayout.EndHorizontal();

            if (contactRouter.Mode != DexterousInputLabMode.Piano)
            {
                GUILayout.Label("Typed text", GUI.skin.label);
                GUILayout.Label(keyboard.Text ?? string.Empty, GUI.skin.textArea,
                    GUILayout.Height(38));
                GUILayout.Label(TypingProgressSummary());
                GUILayout.Label(LastKeyFeedbackSummary());
            }
            string status = contactRouter.Mode + " · " + _view +
                (trackedProvider != null && trackedProvider.IsActive && trackedProvider.SourceCategory == "device"
                    ? " · hand tracking active" : " · software pose controls");
            if (_trialStarted)
            {
                double end = _trialEnded ? _trialEndTime : Time.realtimeSinceStartupAsDouble;
                status += " · trial " + Math.Max(0d, end - _trialStartTime).ToString("F1") + " s";
            }
            GUILayout.Label(status);
            if (!string.IsNullOrEmpty(_uiError)) GUILayout.Label("Export error: " + _uiError);
            if (showDiagnostics)
            {
                if (!string.IsNullOrEmpty(_lastExportPath)) GUILayout.Label("Exported: " + _lastExportPath);
                if (!string.IsNullOrEmpty(_lastScreenshotPath)) GUILayout.Label("Screenshot: " + _lastScreenshotPath);
                _diagnosticsScrollPosition = GUILayout.BeginScrollView(
                    _diagnosticsScrollPosition, false, true,
                    GUILayout.Height(Mathf.Max(120f, panelHeight - 205f)));
                GUILayout.Label("Scene sampler binding: " + _samplerBindingStatus);
                GUILayout.Label("Host drains/frame total: " + contactRouter.DrainCalls +
                    " · events: " + contactRouter.DrainedEventCount +
                    " · submit refusals: " + contactRouter.HostSubmitRefusals +
                    " · valid submits ok/refused: " + contactRouter.ValidSampleSubmitAccepts + "/" +
                    contactRouter.ValidSampleSubmitRefusals +
                    " · invalid refused: " + contactRouter.InvalidSampleSubmitRefusals +
                    " · missing fresh frames: " + contactRouter.MissingFrameCount);
                if (trackedProvider != null)
                    GUILayout.Label("Provider accepted frames L/R: " +
                        trackedProvider.AcceptedSamples(SeatedHandSide.Left) + "/" +
                        trackedProvider.AcceptedSamples(SeatedHandSide.Right) +
                        " · typed valid L/R: " +
                        trackedProvider.IsTypedPayloadValid(SeatedHandSide.Left) + "/" +
                        trackedProvider.IsTypedPayloadValid(SeatedHandSide.Right));
                bool routedLeft = inputRouter != null && inputRouter.TryGetRoutedFrame(
                    SeatedHandSide.Left, out _, out _, out _, out _);
                bool routedRight = inputRouter != null && inputRouter.TryGetRoutedFrame(
                    SeatedHandSide.Right, out _, out _, out _, out _);
                bool freshLeft = inputRouter != null && inputRouter.IsFreshRoutedSample(
                    SeatedHandSide.Left);
                bool freshRight = inputRouter != null && inputRouter.IsFreshRoutedSample(
                    SeatedHandSide.Right);
                bool hostLeft = host != null && host.TryGetContactFrame(
                    SeatedHandSide.Left, out _, out _, out _);
                bool hostRight = host != null && host.TryGetContactFrame(
                    SeatedHandSide.Right, out _, out _, out _);
                var samplers = contactRouter.handSamplers;
                bool leftSampler = samplers != null && samplers.Length > 0 &&
                    samplers[0] != null;
                bool rightSampler = samplers != null && samplers.Length > 1 &&
                    samplers[1] != null;
                GUILayout.Label("Routed L/R: " + routedLeft + "/" + routedRight +
                    " · fresh: " + freshLeft + "/" + freshRight +
                    " · Host contact frame: " + hostLeft + "/" + hostRight);
                GUILayout.Label("Host contact-joint eligibility (thumb→little): " +
                    ContactJointMask(SeatedHandSide.Left) + " / " +
                    ContactJointMask(SeatedHandSide.Right));
                GUILayout.Label("Shared Host gate: enter ≤ -0.005 m · release ≥ +0.005 m · 2 fresh samples");
                GUILayout.Label("Tip board u/n/v (m) · selected target@signed distance (m), left / right:");
                for (int fingerIndex = 0; fingerIndex < 5; fingerIndex++)
                {
                    var finger = (Neuralife.VirtualHand.Interaction.FingerContactFinger)fingerIndex;
                    GUILayout.Label(finger + "  " +
                        TipBoardCoordinates(Neuralife.VirtualHand.Interaction.FingerContactHand.Left, finger) +
                        " / " +
                        TipBoardCoordinates(Neuralife.VirtualHand.Interaction.FingerContactHand.Right, finger) +
                        "  · " +
                        ContactPreview(Neuralife.VirtualHand.Interaction.FingerContactHand.Left, finger) +
                        " / " +
                        ContactPreview(Neuralife.VirtualHand.Interaction.FingerContactHand.Right, finger));
                }
                GUILayout.Label("Contact samplers L/R present/resolved: " +
                    leftSampler + "/" + (leftSampler && samplers[0].IsResolved) + " · " +
                    rightSampler + "/" + (rightSampler && samplers[1].IsResolved) +
                    " · missing samplers: " + contactRouter.MissingSamplerCount +
                    " · last refusal: " + (string.IsNullOrEmpty(contactRouter.LastRefusal)
                        ? "none" : contactRouter.LastRefusal));
                GUILayout.Label("Keyboard candidates: " + keyboard.CandidateCount +
                    " · accepted downs: " + keyboard.AcceptedDownCount +
                    " · typed refusals: " + keyboard.RefusedCount +
                    " · live episodes: " + keyboard.ActiveEpisodeCount);
                GUILayout.Label("Keyboard last refusal: " +
                    (string.IsNullOrEmpty(keyboard.LastRefusal)
                        ? "none" : keyboard.LastRefusal));
                var textTrace = keyboard.Trace;
                if (textTrace.Count > 0)
                {
                    FingertipTextEvent latest = textTrace[textTrace.Count - 1];
                    GUILayout.Label("Keyboard latest Host event: " + latest.Kind +
                        " · " + latest.Tip + " · " + latest.Target +
                        " · seq=" + latest.HostSequence + " ep=" + latest.EpisodeId +
                        " · accepted/applied=" + latest.Accepted + "/" + latest.Applied +
                        " · " + (string.IsNullOrEmpty(latest.RefusalReason)
                            ? "none" : latest.RefusalReason));
                }
                GUILayout.Label(piano != null ? piano.SummaryLine() : "Piano unavailable");
                GUILayout.EndScrollView();
            }
            GUILayout.EndArea();
        }

        private string TypingProgressSummary()
        {
            string reference = _trialStarted && !_trialEnded
                ? _trialReferenceText : (CurrentReferenceText ?? string.Empty);
            string typed = keyboard != null ? (keyboard.Text ?? string.Empty) : string.Empty;
            int matched = 0;
            int compared = Math.Min(reference.Length, typed.Length);
            while (matched < compared && reference[matched] == typed[matched]) matched++;

            string progress = "Progress: " + matched + "/" + reference.Length;
            if (matched < compared) progress += " · mismatch at " + (matched + 1);
            if (reference.Length == 0) return progress + " · enter a reference text";
            if (typed.Length > reference.Length)
                return progress + " · extra input " + (typed.Length - reference.Length);
            if (matched >= reference.Length) return progress + " · complete";
            return !IsNineKeyMode && keyboard != null && keyboard.TouchMode == KeyboardTouchMode.StandardTouchTyping
                ? progress + " · " + NextKeyGuidance(reference[matched])
                : progress + " · next: " + reference[matched] + " · any fingertip";
        }

        private static string NextKeyGuidance(char expected)
        {
            char upper = char.ToUpperInvariant(expected);
            if (upper >= 'A' && upper <= 'Z')
            {
                KeyboardLab.Finger finger = KeyboardLab.FingerFor(expected);
                string hand = (int)finger <= (int)KeyboardLab.Finger.LeftIndex ? "Left" : "Right";
                string guidance = "next: " + expected + " · " + hand + " " + finger.ToString().Replace(hand, string.Empty).Trim();
                if (char.IsUpper(expected))
                    guidance += " + " + (hand == "Left" ? "Right" : "Left") + " pinky Shift";
                return guidance;
            }
            if (expected == ' ') return "next: Space · either thumb";
            if (expected == '\n' || expected == '\r') return "next: Enter · right pinky";
            if (expected == '\b') return "next: Backspace · right pinky";
            return "next: unsupported character";
        }

        private string LastKeyFeedbackSummary()
        {
            if (keyboard == null || keyboard.Trace.Count == 0)
                return "Key feedback: waiting for a spatial touch";
            FingertipTextEvent latest = keyboard.Trace[keyboard.Trace.Count - 1];
            string outcome = latest.Accepted
                ? (latest.Applied ? "accepted" : "accepted · no text change")
                : "rejected: " + (string.IsNullOrEmpty(latest.RefusalReason)
                    ? "unspecified" : latest.RefusalReason);
            return "Key feedback: " + latest.Kind + " · " + latest.Tip + " → " +
                latest.Target + " · " + outcome;
        }

        private string TipBoardCoordinates(
            Neuralife.VirtualHand.Interaction.FingerContactHand hand,
            Neuralife.VirtualHand.Interaction.FingerContactFinger finger)
        {
            int handIndex = (int)hand;
            Neuralife.VirtualHand.Interaction.Geometry.ElenaSkinContactSampler[] samplers = contactRouter != null
                ? contactRouter.handSamplers : null;
            if (samplers == null || (uint)handIndex >= (uint)samplers.Length ||
                samplers[handIndex] == null || contactRouter.board == null)
                return "unavailable";
            if (!samplers[handIndex].TryGetTipTransform(
                    finger, out Transform tip, out _) || tip == null)
                return "unavailable";
            Vector3 local = contactRouter.board.InverseTransformPoint(tip.position);
            return local.x.ToString("F3", CultureInfo.InvariantCulture) + "/" +
                local.y.ToString("F3", CultureInfo.InvariantCulture) + "/" +
                local.z.ToString("F3", CultureInfo.InvariantCulture);
        }

        private string ContactPreview(
            Neuralife.VirtualHand.Interaction.FingerContactHand hand,
            Neuralife.VirtualHand.Interaction.FingerContactFinger finger)
        {
            if (contactRouter == null ||
                !contactRouter.TryGetContactPreview(hand, finger,
                    out string target, out float signedDistanceM))
                return "no target";

            return target + "@" + signedDistanceM.ToString(
                "+0.000;-0.000;0.000", CultureInfo.InvariantCulture);
        }

        private string ContactJointMask(SeatedHandSide side)
        {
            if (inputRouter == null || !inputRouter.TryGetRoutedFrame(side,
                    out HandTrackingFrame frame, out _, out _, out _))
                return "stale";
            var mask = new StringBuilder(5);
            for (int finger = 0; finger < 5; finger++)
            {
                int tip = (int)TrackedJoint.ThumbTip + 5 * finger;
                bool eligible = frame.wristPositionValid && frame.wristRotationValid &&
                    frame.jointValidity != null && frame.jointValidity.Length >= tip &&
                    frame.jointValidity[tip - 2] && frame.jointValidity[tip - 1];
                mask.Append(eligible ? '1' : '0');
            }
            return (frame.wristPositionValid ? "w1" : "w0") +
                (frame.wristRotationValid ? "r1" : "r0") + ":" + mask +
                "/n=" + (frame.jointValidity == null ? 0 : frame.jointValidity.Length);
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var escaped = new StringBuilder(value.Length + 8);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '\\': escaped.Append("\\\\"); break;
                    case '"': escaped.Append("\\\""); break;
                    case '\b': escaped.Append("\\b"); break;
                    case '\f': escaped.Append("\\f"); break;
                    case '\n': escaped.Append("\\n"); break;
                    case '\r': escaped.Append("\\r"); break;
                    case '\t': escaped.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            escaped.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            escaped.Append(c);
                        break;
                }
            }
            return escaped.ToString();
        }

        private static string NumberOrNull(double value) =>
            double.IsNaN(value) || double.IsInfinity(value)
                ? "null" : value.ToString("R", CultureInfo.InvariantCulture);
    }
}
