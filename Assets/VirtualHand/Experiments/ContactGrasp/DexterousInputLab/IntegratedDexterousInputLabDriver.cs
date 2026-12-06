using System;
using System.Globalization;
using System.IO;
using System.Text;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    [Serializable]
    public struct KeyboardVisualKey
    {
        public int ObjectId;
        public Renderer KeyRenderer;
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
        public KeyboardVisualKey[] keyboardVisuals = Array.Empty<KeyboardVisualKey>();

        [TextArea(1, 3)] public string referenceText = "neuralife";
        public string exportDirectory = "DexterousInputLab";
        public bool showDiagnostics;

        private MaterialPropertyBlock _propertyBlock;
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
        private int _exportCount;

        public bool TrialStarted => _trialStarted;
        public bool TrialEnded => _trialEnded;
        public string LastExportPath => _lastExportPath;
        public string LastScreenshotPath => _lastScreenshotPath;
        public string UiError => _uiError;
        public int ExportCount => _exportCount;

        private void Awake()
        {
            _propertyBlock = new MaterialPropertyBlock();
            if (trackedProvider != null && softwarePoseSource != null &&
                trackedProvider.AttachedSource == null)
                trackedProvider.SetSource(softwarePoseSource);
            ApplyView();
        }

        private void Update()
        {
            RefreshKeyboardFeedback();
        }

        private void LateUpdate()
        {
            if (_pendingTrialStart && contactRouter != null &&
                contactRouter.ActiveObjectByActor.Count == 0)
            {
                _pendingTrialStart = false;
                ResetSessionData();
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
        }

        public void SetView(bool firstPerson)
        {
            _view = firstPerson ? "FirstPerson" : "External";
            ApplyView();
        }

        private void ApplyView()
        {
            bool firstPerson = _view == "FirstPerson";
            if (firstPersonCamera != null) firstPersonCamera.enabled = firstPerson;
            if (externalCamera != null) externalCamera.enabled = !firstPerson;
        }

        public void BeginTrial()
        {
            if (contactRouter != null)
                contactRouter.CancelContactsForModeChange();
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
            string textJson = keyboard.ExportTrace(referenceText,
                keyboard.Text, elapsed);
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
                .Append(",\"measured_device_input\":")
                .Append(trackedProvider != null && trackedProvider.SourceCategory == "device" ? "true" : "false")
                .Append(",\"automatic_assistance_active\":false")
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

        private void RefreshKeyboardFeedback()
        {
            if (contactRouter == null || keyboardVisuals == null) return;
            for (int i = 0; i < keyboardVisuals.Length; i++)
            {
                Renderer renderer = keyboardVisuals[i].KeyRenderer;
                if (renderer == null) continue;
                bool active = contactRouter.GetActiveHolders(keyboardVisuals[i].ObjectId) > 0;
                _propertyBlock.Clear();
                _propertyBlock.SetColor("_Color", active
                    ? new Color(0.18f, 0.88f, 0.92f)
                    : new Color(0.72f, 0.77f, 0.81f));
                renderer.SetPropertyBlock(_propertyBlock);
            }
        }

        private void OnGUI()
        {
            if (contactRouter == null || keyboard == null) return;
            GUILayout.BeginArea(new Rect(Mathf.Max(300, Screen.width * 0.24f), 10,
                Mathf.Min(650, Screen.width * 0.52f), 200), GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Dexterous Input Lab", GUI.skin.label);
            if (GUILayout.Button("Keyboard", GUILayout.Width(90))) SetMode(DexterousInputLabMode.Keyboard);
            if (GUILayout.Button("Piano", GUILayout.Width(70))) SetMode(DexterousInputLabMode.Piano);
            if (GUILayout.Button("Free practice", GUILayout.Width(100))) SetMode(DexterousInputLabMode.FreePractice);
            if (GUILayout.Button(_view == "FirstPerson" ? "External view" : "First-person", GUILayout.Width(105)))
                SetView(_view != "FirstPerson");
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Reference", GUILayout.Width(65));
            referenceText = GUILayout.TextField(referenceText ?? string.Empty, GUILayout.MinWidth(120));
            if (!_trialStarted || _trialEnded)
            {
                if (GUILayout.Button(_trialEnded ? "New trial" : "Start trial", GUILayout.Width(95))) BeginTrial();
            }
            else if (GUILayout.Button("End trial", GUILayout.Width(95))) EndTrial();
            if (GUILayout.Button("Reset", GUILayout.Width(70))) ResetSession();
            if (GUILayout.Button("Export", GUILayout.Width(70))) ExportNow();
            if (GUILayout.Button("Screenshot", GUILayout.Width(90))) CaptureScreenshot();
            if (GUILayout.Button(showDiagnostics ? "Hide status" : "Status", GUILayout.Width(85)))
                showDiagnostics = !showDiagnostics;
            GUILayout.EndHorizontal();

            if (contactRouter.Mode != DexterousInputLabMode.Piano)
            {
                GUILayout.Label("Input text", GUI.skin.label);
                GUILayout.TextArea(keyboard.Text, GUILayout.Height(48));
            }
            string status = contactRouter.Mode + " · " + _view + " · " + PoseSourceLabel();
            if (_trialStarted)
            {
                double end = _trialEnded ? _trialEndTime : Time.realtimeSinceStartupAsDouble;
                status += " · trial " + Math.Max(0d, end - _trialStartTime).ToString("F1") + " s";
            }
            GUILayout.Label(status);
            if (!string.IsNullOrEmpty(_lastExportPath)) GUILayout.Label("Exported: " + _lastExportPath);
            if (!string.IsNullOrEmpty(_lastScreenshotPath)) GUILayout.Label("Screenshot: " + _lastScreenshotPath);
            if (!string.IsNullOrEmpty(_uiError)) GUILayout.Label("Export error: " + _uiError);
            if (showDiagnostics)
            {
                GUILayout.Label("Host drains/frame total: " + contactRouter.DrainCalls +
                    " · events: " + contactRouter.DrainedEventCount +
                    " · submit refusals: " + contactRouter.HostSubmitRefusals +
                    " · missing fresh frames: " + contactRouter.MissingFrameCount);
                GUILayout.Label("Keyboard candidates: " + keyboard.CandidateCount +
                    " · accepted downs: " + keyboard.AcceptedDownCount +
                    " · typed refusals: " + keyboard.RefusedCount +
                    " · live episodes: " + keyboard.ActiveEpisodeCount);
                GUILayout.Label(piano != null ? piano.SummaryLine() : "Piano unavailable");
            }
            GUILayout.EndArea();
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
